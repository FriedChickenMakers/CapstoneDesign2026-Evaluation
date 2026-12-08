package com.capstonedesign2026.platform

import android.Manifest
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.hardware.Sensor
import android.hardware.SensorEvent
import android.hardware.SensorEventListener
import android.hardware.SensorManager
import android.os.Build
import android.os.Handler
import android.os.HandlerThread
import android.os.SystemClock
import android.provider.Settings
import android.util.AtomicFile
import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject
import java.io.File
import java.util.UUID

/** Same-process bridge/service owner. Disk contains bounded counts, never raw sensor samples. */
internal object PracticeWalkRepository {
    private const val SOURCE = "ANDROID_STEP_SENSOR"
    internal data class Entry(val sessionId: String, val start: Long, val ephemeral: Boolean,
        val epoch: String, var token: String = UUID.randomUUID().toString(),
        var counter: PracticeWalkCounter = PracticeWalkCounter(), var tracking: Boolean = false,
        var status: String = PlatformStatus.NO_DATA, var message: String = "걸음 센서를 준비하고 있어요.")
    private val actual = linkedMapOf<String, Entry>()
    private val temporary = linkedMapOf<String, Entry>()
    private val requestedEphemeral = hashMapOf<String, Boolean>()
    private var active: Entry? = null
    private var inAppListener: InAppWalkListener? = null
    private var loadedEpoch = ""
    private var loaded = false
    private val unknownBoot = UUID.randomUUID().toString()

    private class InAppWalkListener(
        val context: Context, val manager: SensorManager, val token: String
    ) : SensorEventListener {
        val thread = HandlerThread("CapstonePracticeWalk")
        var sensor: Sensor? = null
        override fun onSensorChanged(event: SensorEvent?) {
            if (event != null) acceptInAppReading(this, event)
        }
        override fun onAccuracyChanged(sensor: Sensor?, accuracy: Int) = Unit
    }

    @Synchronized private fun acceptInAppReading(listener: InAppWalkListener, reading: SensorEvent) {
        if (listener !== inAppListener || listener.sensor !== reading.sensor || reading.values.isEmpty()) return
        if (!event(listener.context, listener.token, reading.values[0], reading.timestamp)) stopInApp()
    }

    private fun stopInApp() {
        val listener = inAppListener ?: return
        inAppListener = null
        try { listener.manager.unregisterListener(listener) }
        finally { listener.thread.quitSafely() }
    }

    private fun startInApp(context: Context, manager: SensorManager, token: String) {
        val listener = InAppWalkListener(context, manager, token)
        inAppListener = listener
        listener.thread.start()
        val handler = Handler(checkNotNull(listener.thread.looper))
        for (sensorType in listOf(Sensor.TYPE_STEP_DETECTOR, Sensor.TYPE_STEP_COUNTER)) {
            val sensor = manager.getDefaultSensor(sensorType) ?: continue
            val activation = SystemClock.elapsedRealtimeNanos()
            if (!manager.registerListener(listener, sensor, SensorManager.SENSOR_DELAY_NORMAL, 0, handler)) continue
            listener.sensor = sensor
            val source = if (sensorType == Sensor.TYPE_STEP_DETECTOR) PracticeWalkCounter.DETECTOR else PracticeWalkCounter.COUNTER
            if (!registered(context, token, source, visibleActivationNanos = activation)) {
                fail(token, PlatformStatus.ERROR, "걸음 센서를 준비하지 못했어요.")
                stopInApp()
            }
            return
        }
        fail(token, PlatformStatus.UNSUPPORTED, "휴대폰 걸음 센서를 사용할 수 없어요.")
    }

    private fun key(id: String, start: Long) = "$id/$start"
    private fun file(context: Context): AtomicFile {
        val directory = File(context.filesDir, "platform/practice-walk")
        return AtomicFile(File(directory, "counts.json"))
    }
    private fun load(context: Context) {
        val epoch = NativeLocalReset.epoch(context)
        if (loaded && loadedEpoch == epoch) return
        loaded=false
        stopInApp()
        actual.clear(); temporary.clear(); requestedEphemeral.clear(); active = null
        val atomic = file(context)
        if (!atomic.baseFile.exists() && !File(atomic.baseFile.path + ".bak").exists()) { loadedEpoch=epoch; loaded=true; return }
        // I/O failures are surfaced. A readable but invalid checkpoint cannot
        // prevent a new registration from recovering Unity's saved total.
        val text = atomic.openRead().bufferedReader().use { it.readText() }
        try {
            val json = JSONObject(text)
            if (json.getString("epoch") == epoch) {
                val items = json.getJSONArray("sessions")
                for (i in 0 until minOf(items.length(), 16)) {
                    val item = items.optJSONObject(i) ?: continue
                    val id = item.optString("sessionId")
                    val start = item.optLong("start", 0)
                    val count = item.optLong("count", -1)
                    if (id.isBlank() || id.length > 200 || start <= 0 || count !in 0..PracticeWalkCounter.GOAL) continue
                    val entry = Entry(id, start, false, epoch,
                        counter = PracticeWalkCounter(count, item.optString("sensorType"), item.optString("boot"),
                            item.optLong("baseline", -1), item.optLong("lastTimestamp", -1)))
                    entry.status = PlatformStatus.AVAILABLE
                    entry.message = if (count >= PracticeWalkCounter.GOAL) "30걸음을 확인했어요." else "저장된 걸음 수예요. 다시 시작하면 이어서 측정해요."
                    actual[key(entry.sessionId, entry.start)] = entry
                }
            }
        } catch (_: JSONException) {
            // Keep the damaged file in place until a real count is written atomically.
            actual.clear()
        }
        loadedEpoch=epoch; loaded=true
    }
    private fun persist(context: Context) {
        check(NativeLocalReset.write(context, loadedEpoch) {
            val items = JSONArray()
            actual.values.toList().takeLast(16).forEach { entry ->
                val c = entry.counter
                items.put(JSONObject().put("sessionId", entry.sessionId).put("start", entry.start)
                    .put("count", c.count).put("sensorType", c.sensorType).put("boot", c.boot)
                    .put("baseline", c.baseline).put("lastTimestamp", c.lastTimestamp))
            }
            val bytes = JSONObject().put("epoch", loadedEpoch).put("sessions", items).toString().toByteArray(Charsets.UTF_8)
            val atomic = file(context)
            check(atomic.baseFile.parentFile!!.isDirectory || atomic.baseFile.parentFile!!.mkdirs())
            val stream = atomic.startWrite()
            try { stream.write(bytes); stream.fd.sync(); atomic.finishWrite(stream)
                check(atomic.baseFile.readBytes().contentEquals(bytes)) { "Walking count was not committed" } }
            catch (error: Exception) { atomic.failWrite(stream); throw error }
        }) { "Local reset invalidated walking data" }
    }
    private fun json(entry: Entry): String = JSONObject().put("sessionId", entry.sessionId)
        .put("queryStartEpochMs", entry.start).put("status", entry.status).put("count", entry.counter.count)
        .put("source", SOURCE).put("tracking", entry.tracking).put("sensorType", entry.counter.sensorType)
        .put("message", entry.message).toString()
    private fun failure(id: String, start: Long, status: String, message: String) = json(Entry(id, start, true, "", status=status, message=message))

    internal fun permissionStatus(context: Context): String? = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q &&
        context.checkSelfPermission(Manifest.permission.ACTIVITY_RECOGNITION) != PackageManager.PERMISSION_GRANTED)
        if (PermissionState.wasRuntimeRequested(context, Manifest.permission.ACTIVITY_RECOGNITION)) PlatformStatus.PERMISSION_DENIED
        else PlatformStatus.PERMISSION_REQUIRED else null

    @Synchronized fun start(context: Context, id: String, start: Long, saved: Long, ephemeral: Boolean, inAppOnly: Boolean = false): String { return try {
        require(id.isNotBlank() && id.length <= 200 && start > 0 && start <= System.currentTimeMillis() + 5000 && saved >= 0)
        if (NativeLocalReset.pending(context)) return failure(id,start,PlatformStatus.NO_DATA,"앱 초기화 중이에요.")
        load(context)
        val entries = if (ephemeral) temporary else actual
        requestedEphemeral[key(id,start)]=ephemeral
        if (entries.values.any { it.sessionId == id && it.start > start })
            return failure(id,start,PlatformStatus.NO_DATA,"이전 걷기 구간이에요.")
        val existing = entries[key(id,start)]
        val entry = existing ?: Entry(id,start,ephemeral,loadedEpoch)
        if (active === entry && entry.tracking && saved<=entry.counter.count && (inAppListener != null) == inAppOnly) return json(entry)
        active?.let { it.tracking=false; it.message="걸음 측정을 멈췄어요." }
        active = null
        stopInApp()
        val previous = entry.counter.copy()
        entry.counter.count = maxOf(entry.counter.count, saved.coerceAtMost(PracticeWalkCounter.GOAL))
        entries.remove(key(id,start)); entries[key(id,start)] = entry
        while(entries.size>16) entries.remove(entries.keys.first())
        try { if (!ephemeral && entry.counter.count != previous.count) persist(context) }
        catch (error: Exception) { entry.counter=previous; throw error }
        if (entry.counter.count >= PracticeWalkCounter.GOAL) {
            entry.status=PlatformStatus.AVAILABLE; entry.message="30걸음을 확인했어요."
            context.stopService(Intent(context, PracticeWalkService::class.java)); return json(entry)
        }
        permissionStatus(context)?.let { entry.status=it; entry.message="휴대폰 신체 활동 권한이 필요해요."
            context.stopService(Intent(context,PracticeWalkService::class.java)); return json(entry) }
        val manager = context.getSystemService(Context.SENSOR_SERVICE) as SensorManager
        if (manager.getDefaultSensor(Sensor.TYPE_STEP_DETECTOR) == null && manager.getDefaultSensor(Sensor.TYPE_STEP_COUNTER) == null) {
            entry.status=PlatformStatus.UNSUPPORTED; entry.message="휴대폰 걸음 센서가 없어요."
            context.stopService(Intent(context,PracticeWalkService::class.java)); return json(entry)
        }
        entry.status=PlatformStatus.NO_DATA; entry.message="걸음 센서를 준비하고 있어요."
        entry.token=UUID.randomUUID().toString(); active=entry
        try {
            if (inAppOnly) startInApp(context, manager, entry.token)
            else {
                val intent=Intent(context,PracticeWalkService::class.java).putExtra("token",entry.token)
                val started = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O)
                    context.startForegroundService(intent) else context.startService(intent)
                if (started == null) {
                    fail(entry.token, PlatformStatus.SERVICE_UNAVAILABLE, "걸음 센서를 시작하지 못했어요. 다시 시도해 주세요.")
                }
            }
        } catch (_: Exception) {
            entry.status=permissionStatus(context) ?: PlatformStatus.SERVICE_UNAVAILABLE
            entry.message="걸음 센서를 시작하지 못했어요. 다시 시도해 주세요."; active=null
            stopInApp()
        }
        json(entry)
    } catch (_: Exception) {
        context.stopService(Intent(context,PracticeWalkService::class.java))
        failure(id,start,PlatformStatus.ERROR,"걸음 기록을 저장하지 못했어요. 다시 시도해 주세요.")
    } }

    @Synchronized fun snapshot(context: Context, id: String, start: Long): String { return try {
        if (NativeLocalReset.pending(context)) return failure(id,start,PlatformStatus.NO_DATA,"앱 초기화 중이에요.")
        load(context)
        val entry = active?.takeIf { it.sessionId==id && it.start==start }
            ?: (if(requestedEphemeral[key(id,start)]==true) temporary[key(id,start)] else actual[key(id,start)])
            ?: return failure(id,start,PlatformStatus.NO_DATA,"이 걷기 구간의 측정을 시작해 주세요.")
        if(entry.tracking) permissionStatus(context)?.let {
            fail(entry.token,it,"휴대폰 신체 활동 권한이 필요해요.")
            context.stopService(Intent(context,PracticeWalkService::class.java))
        }
        json(entry)
    } catch (_:Exception) { failure(id,start,PlatformStatus.ERROR,"저장된 걸음 기록을 읽지 못했어요.") } }

    @Synchronized fun stop(context: Context, id: String, start: Long): String {
        val entry=active?.takeIf { it.sessionId==id && it.start==start }
        if(entry!=null) {
            entry.tracking=false; entry.status=PlatformStatus.AVAILABLE; entry.message="걸음 측정을 멈췄어요."; active=null
            stopInApp()
            context.stopService(Intent(context,PracticeWalkService::class.java))
        }
        return snapshot(context,id,start)
    }
    @Synchronized internal fun current(token: String): Entry? = active?.takeIf { it.token==token }
    @Synchronized internal fun hasActive(): Boolean = active!=null
    @Synchronized internal fun registered(context: Context, token: String, type: String,
        visibleActivationNanos: Long? = null): Boolean {
        val entry=current(token) ?: return false
        if(!NativeLocalReset.current(context,entry.epoch)) return false
        val boot = Settings.Global.getInt(context.contentResolver, Settings.Global.BOOT_COUNT, -1)
        val previous=entry.counter.copy()
        // Visible registrations reset the lifetime baseline while retaining the
        // most recent same-boot timestamp to fence stale callbacks.
        entry.counter.register(type, if(boot>=0) boot.toString() else unknownBoot,
            visibleActivationNanos ?: SystemClock.elapsedRealtimeNanos(), resetBaseline = visibleActivationNanos != null)
        return try {
            // An in-app baseline is always rebuilt after stopping or restarting.
            if(!entry.ephemeral && visibleActivationNanos == null)persist(context)
            entry.tracking=true
            val preparing=type==PracticeWalkCounter.COUNTER && entry.counter.baseline<0
            entry.status=if(preparing)PlatformStatus.NO_DATA else PlatformStatus.AVAILABLE
            entry.message=if(preparing)"걸음 센서 준비 중 · 잠시만 기다려 주세요." else "휴대폰으로 걸음을 측정하고 있어요."
            true
        } catch (_:Exception) { entry.counter=previous; fail(token,PlatformStatus.ERROR,"걸음 기록을 저장하지 못했어요."); false }
    }
    @Synchronized internal fun event(context: Context, token: String, value: Float, timestamp: Long): Boolean {
        val entry=current(token) ?: return false
        if(!NativeLocalReset.current(context,entry.epoch)) { fail(token,PlatformStatus.NO_DATA,"앱 초기화로 측정을 멈췄어요."); return false }
        if(!entry.tracking) return false
        permissionStatus(context)?.let { fail(token,it,"휴대폰 신체 활동 권한이 필요해요."); return false }
        val inApp = inAppListener?.token == token
        val next=entry.counter.copy()
        val accepted = if (inApp) next.observeInApp(value,timestamp) else next.observe(value,timestamp)
        if(!accepted) return true
        val previous=entry.counter; entry.counter=next
        try { if(!entry.ephemeral && (!inApp || next.count != previous.count))persist(context) }
        catch (_:Exception) { entry.counter=previous; fail(token,PlatformStatus.ERROR,"걸음 기록을 저장하지 못했어요."); return false }
        entry.status=PlatformStatus.AVAILABLE; entry.message="휴대폰으로 걸음을 측정하고 있어요."
        if(next.count>=PracticeWalkCounter.GOAL) { entry.tracking=false; entry.message="30걸음을 확인했어요."; active=null; return false }
        return true
    }
    @Synchronized internal fun fail(token: String, status: String, message: String) {
        current(token)?.let {
            it.tracking=false; it.status=status; it.message=message; active=null
            stopInApp()
        }
    }
    @Synchronized internal fun destroyed(token: String) {
        current(token)?.let { it.tracking=false; it.message="측정이 중단됐어요. 다시 시작하면 이어서 측정해요."; active=null }
    }
    @Synchronized fun suspend(context: Context) {
        active?.let { it.tracking=false; it.message="걸음 측정을 멈췄어요." }; active=null
        stopInApp()
        context.stopService(Intent(context,PracticeWalkService::class.java))
    }
    @Synchronized fun reset() { stopInApp(); active=null; actual.clear(); temporary.clear(); requestedEphemeral.clear(); loadedEpoch=""; loaded=false }
}
