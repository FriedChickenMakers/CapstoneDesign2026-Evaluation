package com.capstonedesign2026.platform

import android.Manifest
import android.app.Application
import android.app.Activity
import android.content.Context
import android.content.Intent
import android.hardware.Sensor
import android.hardware.SensorEvent
import android.hardware.SensorEventListener
import android.hardware.SensorManager
import android.os.SystemClock
import androidx.test.core.app.ApplicationProvider
import org.json.JSONObject
import org.junit.After
import org.junit.Assert.*
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.Robolectric
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import org.robolectric.shadows.ShadowSensor
import org.robolectric.shadows.ShadowSystemClock
import org.robolectric.util.ReflectionHelpers
import java.time.Duration
import java.io.File

/** Synthetic sensor values and sandbox storage; no device, Health Connect query, wallet or telemetry. */
@RunWith(RobolectricTestRunner::class)
@Config(sdk=[33,35],shadows=[AtomicFileRenameShadow::class])
class PracticeWalkLifecycleTest {
    private lateinit var app: Application
    private val id="synthetic-p22"
    private var start=0L
    @Before fun setup() {
        app=ApplicationProvider.getApplicationContext()
        PracticeWalkRepository.reset()
        start=System.currentTimeMillis()-1000
        shadowOf(app).grantPermissions(Manifest.permission.ACTIVITY_RECOGNITION)
        val manager=app.getSystemService(Context.SENSOR_SERVICE) as SensorManager
        shadowOf(manager).addSensor(ShadowSensor.newInstance(Sensor.TYPE_STEP_DETECTOR))
    }
    @After fun cleanup() { PracticeWalkRepository.reset() }
    private fun begin(id: String=this.id, start: Long=this.start, saved: Long=0, temporary: Boolean=false): JSONObject =
        JSONObject(PracticeWalkRepository.start(app,id,start,saved,temporary))
    private fun snapshot(id: String=this.id, start: Long=this.start)=JSONObject(PracticeWalkRepository.snapshot(app,id,start))
    private fun active(): PracticeWalkRepository.Entry {
        val field=PracticeWalkRepository.javaClass.getDeclaredField("active").apply { isAccessible=true }
        return field.get(PracticeWalkRepository) as PracticeWalkRepository.Entry
    }
    private fun register(type: String=PracticeWalkCounter.DETECTOR): String {
        val token=active().token
        assertTrue(PracticeWalkRepository.registered(app,token,type))
        return token
    }
    @Test fun registeredZeroIsAvailableAndForegroundBackgroundResumeKeepsOneWindow() {
        begin(); val token=register(); val first=snapshot()
        assertEquals("AVAILABLE",first.getString("status")); assertEquals(0,first.getInt("count")); assertTrue(first.getBoolean("tracking"))
        val time=SystemClock.elapsedRealtimeNanos()+10
        assertTrue(PracticeWalkRepository.event(app,token,1f,time))
        // There is no Activity pause hook: the same foreground-service lease keeps collecting in background.
        assertTrue(PracticeWalkRepository.event(app,token,1f,time+1))
        begin(saved=1)
        assertEquals(token,active().token); assertEquals(2,snapshot().getInt("count"))
        PracticeWalkRepository.event(app,token,1f,time+1)
        assertEquals(2,snapshot().getInt("count"))
    }
    @Test fun coldProcessLoadsCountWithTheOrdinaryEmptyResetEpoch() {
        assertEquals("",NativeLocalReset.epoch(app))
        begin(); val token=register(PracticeWalkCounter.COUNTER)
        PracticeWalkRepository.event(app,token,100f,100)
        PracticeWalkRepository.event(app,token,107f,101)
        PracticeWalkRepository.reset() // Simulate losing all process-local state, retaining the AtomicFile.
        assertEquals(7,snapshot().getInt("count")); assertFalse(snapshot().getBoolean("tracking"))
        begin(); val resumed=register(PracticeWalkCounter.COUNTER)
        PracticeWalkRepository.event(app,resumed,110f,102)
        assertEquals(10,snapshot().getInt("count"))
    }
    @Test fun staleStopAndOldCallbackCannotTouchTheNewWindow() {
        begin(); val old=register()
        begin("synthetic-next",start+1); val next=register()
        PracticeWalkRepository.stop(app,id,start)
        assertFalse(PracticeWalkRepository.event(app,old,1f,SystemClock.elapsedRealtimeNanos()+1))
        assertEquals(next,active().token)
        assertTrue(snapshot("synthetic-next",start+1).getBoolean("tracking"))
        assertEquals("NO_DATA",snapshot(id,start-1).getString("status"))
    }
    @Test fun thirtyStopsWithoutRestartAndWithoutRewards() {
        begin(); val token=register(); val time=SystemClock.elapsedRealtimeNanos()+1
        repeat(30) { PracticeWalkRepository.event(app,token,1f,time+it) }
        assertFalse(PracticeWalkRepository.hasActive()); assertEquals(30,snapshot().getInt("count"))
        assertFalse(begin(saved=30).getBoolean("tracking")); assertEquals("AVAILABLE",snapshot().getString("status"))
        assertFalse(PracticeWalkRepository.event(app,token,1f,time+100))
    }
    @Test fun permissionDeniedMissingSensorAndRegistrationFailureKeepIdentity() {
        shadowOf(app).denyPermissions(Manifest.permission.ACTIVITY_RECOGNITION)
        val denied=begin()
        assertEquals("PERMISSION_REQUIRED",denied.getString("status")); assertEquals(id,denied.getString("sessionId")); assertEquals(start,denied.getLong("queryStartEpochMs"))
        PermissionState.markRuntimeRequested(app,Manifest.permission.ACTIVITY_RECOGNITION)
        assertEquals("PERMISSION_DENIED",begin().getString("status"))
        shadowOf(app).grantPermissions(Manifest.permission.ACTIVITY_RECOGNITION)
        val manager=app.getSystemService(Context.SENSOR_SERVICE) as SensorManager
        shadowOf(manager).removeSensor(manager.getDefaultSensor(Sensor.TYPE_STEP_DETECTOR))
        assertEquals("UNSUPPORTED",begin().getString("status"))
        shadowOf(manager).addSensor(ShadowSensor.newInstance(Sensor.TYPE_STEP_DETECTOR))
        begin(); val token=active().token
        PracticeWalkRepository.fail(token,"SERVICE_UNAVAILABLE","synthetic registration failure")
        assertEquals("SERVICE_UNAVAILABLE",snapshot().getString("status")); assertFalse(snapshot().getBoolean("tracking"))
    }
    @Test fun permissionRevocationStopsBeforeAnotherCountCanBeSaved() {
        begin(); val token=register()
        shadowOf(app).denyPermissions(Manifest.permission.ACTIVITY_RECOGNITION)
        assertFalse(PracticeWalkRepository.event(app,token,1f,SystemClock.elapsedRealtimeNanos()+1))
        assertEquals(0,snapshot().getInt("count")); assertFalse(snapshot().getBoolean("tracking"))
    }
    @Test fun debugNamespaceCannotOverwriteActualCountEvenForMatchingIdentity() {
        begin(saved=9)
        val durable=File(app.filesDir,"platform/practice-walk/counts.json").readText()
        begin(saved=20,temporary=true); assertEquals(20,snapshot().getInt("count"))
        assertEquals(durable,File(app.filesDir,"platform/practice-walk/counts.json").readText())
        PracticeWalkRepository.stop(app,id,start)
        begin(saved=9); assertEquals(9,snapshot().getInt("count"))
        PracticeWalkRepository.reset(); assertEquals(9,snapshot().getInt("count"))
    }
    @Test fun modeSuspensionAndResetFenceRejectLateEvents() {
        begin(); val token=register()
        PracticeWalkRepository.suspend(app)
        assertFalse(PracticeWalkRepository.event(app,token,1f,SystemClock.elapsedRealtimeNanos()+1))
        begin(); val replacement=register()
        LocalResetEpoch(app.filesDir).begin("synthetic-reset")
        assertFalse(PracticeWalkRepository.event(app,replacement,1f,SystemClock.elapsedRealtimeNanos()+2))
        assertFalse(PracticeWalkRepository.hasActive())
    }
    @Test fun failedAtomicWriteDoesNotPublishTheUncommittedStep() {
        begin(); val token=register()
        val blocker=File(app.filesDir,"platform/practice-walk/counts.json.new")
        assertTrue(blocker.mkdir()); File(blocker,"synthetic-block").writeText("fixture")
        assertFalse(PracticeWalkRepository.event(app,token,1f,SystemClock.elapsedRealtimeNanos()+1))
        assertEquals(0,snapshot().getInt("count")); assertEquals("ERROR",snapshot().getString("status"))
        assertFalse(snapshot().getBoolean("tracking"))
    }
    @Test fun foregroundPromotionExceptionReportsFailureWithoutCrashing() {
        begin(); val token=active().token
        val controller=Robolectric.buildService(PracticeWalkService::class.java).create()
        val service=controller.get()
        shadowOf(service).setThrowInStartForeground(SecurityException("synthetic foreground denial"))
        service.onStartCommand(Intent().putExtra("token",token),0,1)
        assertEquals("SERVICE_UNAVAILABLE",snapshot().getString("status")); assertFalse(snapshot().getBoolean("tracking"))
        assertTrue(shadowOf(service).isStoppedBySelf)
        controller.destroy()
    }
    @Test fun actualServicePrefersDetectorAndOldCallbackCannotStopReplacementStart() {
        val manager=app.getSystemService(Context.SENSOR_SERVICE) as SensorManager
        shadowOf(manager).addSensor(ShadowSensor.newInstance(Sensor.TYPE_STEP_COUNTER))
        begin(); val old=active().token
        val controller=Robolectric.buildService(PracticeWalkService::class.java).create()
        val service=controller.get()
        service.onStartCommand(Intent().putExtra("token",old),0,1)
        assertEquals("STEP_DETECTOR",snapshot().getString("sensorType"))
        begin("synthetic-next",start+1); val next=active().token
        val event=sensorEvent(checkNotNull(manager.getDefaultSensor(Sensor.TYPE_STEP_DETECTOR)),1f,SystemClock.elapsedRealtimeNanos()+10)
        service.onSensorChanged(event)
        assertFalse(shadowOf(service).isStoppedBySelf)
        service.onStartCommand(Intent().putExtra("token",next),0,2)
        event.timestamp=SystemClock.elapsedRealtimeNanos()+20; service.onSensorChanged(event)
        assertEquals(1,snapshot("synthetic-next",start+1).getInt("count"))
        controller.destroy()
        assertFalse(shadowOf(manager).hasListener(service))
    }
    @Test fun actualServiceCounterFallbackPreparesBaselineBeforeShowingMeasuredZero() {
        val manager=app.getSystemService(Context.SENSOR_SERVICE) as SensorManager
        shadowOf(manager).removeSensor(manager.getDefaultSensor(Sensor.TYPE_STEP_DETECTOR))
        val counter=ShadowSensor.newInstance(Sensor.TYPE_STEP_COUNTER); shadowOf(manager).addSensor(counter)
        begin(); val token=active().token
        val controller=Robolectric.buildService(PracticeWalkService::class.java).create()
        val service=controller.get(); service.onStartCommand(Intent().putExtra("token",token),0,1)
        assertEquals("NO_DATA",snapshot().getString("status")); assertTrue(snapshot().getBoolean("tracking"))
        val event=sensorEvent(counter,100f,SystemClock.elapsedRealtimeNanos()+1)
        service.onSensorChanged(event)
        assertEquals("AVAILABLE",snapshot().getString("status")); assertEquals(0,snapshot().getInt("count"))
        event.values[0]=103f; event.timestamp+=1; service.onSensorChanged(event)
        assertEquals(3,snapshot().getInt("count")); controller.destroy()
    }
    private fun sensorEvent(source: Sensor, value: Float, nanos: Long): SensorEvent =
        ReflectionHelpers.callConstructor(SensorEvent::class.java,
            ReflectionHelpers.ClassParameter.from(Int::class.javaPrimitiveType!!, 1)).apply {
            sensor=source; values[0]=value; timestamp=nanos
        }

    private fun inAppListener(): SensorEventListener =
        PracticeWalkRepository.javaClass.getDeclaredField("inAppListener").apply { isAccessible=true }
            .get(PracticeWalkRepository) as SensorEventListener

    @Test fun inAppCounterUsesCachedBaselineAndFencesOldCallbacksAfterResume() {
        val manager=app.getSystemService(Context.SENSOR_SERVICE) as SensorManager
        val sensors=shadowOf(manager)
        sensors.removeSensor(manager.getDefaultSensor(Sensor.TYPE_STEP_DETECTOR))
        val counter=ShadowSensor.newInstance(Sensor.TYPE_STEP_COUNTER)
        sensors.addSensor(counter)
        fun beginInApp()=JSONObject(PracticeWalkRepository.start(app,id,start,0,false,inAppOnly=true))
        val checkpoint=File(app.filesDir,"platform/practice-walk/counts.json")

        ShadowSystemClock.advanceBy(Duration.ofMillis(10))
        assertEquals("NO_DATA",beginInApp().getString("status"))
        val first=inAppListener()
        assertTrue(sensors.hasListener(first, counter))
        val cutoff=active().counter.acceptingSince
        first.onSensorChanged(sensorEvent(ShadowSensor.newInstance(Sensor.TYPE_STEP_COUNTER),500f,cutoff-1))
        assertEquals("NO_DATA",snapshot().getString("status"))
        first.onSensorChanged(sensorEvent(counter,100f,cutoff-1))
        assertEquals("AVAILABLE",snapshot().getString("status"))
        assertEquals(0,snapshot().getInt("count"))
        assertFalse(checkpoint.exists())
        first.onSensorChanged(sensorEvent(counter,101f,cutoff))
        assertEquals(1,snapshot().getInt("count"))
        PracticeWalkRepository.stop(app,id,start)
        assertFalse(sensors.hasListener(first))
        first.onSensorChanged(sensorEvent(counter,110f,cutoff+1))
        assertEquals(1,snapshot().getInt("count"))

        val blocker=File(checkpoint.parentFile,"counts.json.new")
        assertTrue(blocker.mkdir())
        File(blocker,"fixture").writeText("synthetic")
        ShadowSystemClock.advanceBy(Duration.ofMillis(10))
        assertEquals("NO_DATA",beginInApp().getString("status"))
        val resumed=inAppListener()
        val restart=active().counter.acceptingSince
        val resumedTimestamp=maxOf(cutoff+2,restart)
        resumed.onSensorChanged(sensorEvent(counter,125f,restart-1))
        assertEquals(1,snapshot().getInt("count"))
        // Unchanged start and baseline-only readings succeed despite the
        // blocked checkpoint. A new counted step must not be published.
        resumed.onSensorChanged(sensorEvent(counter,126f,resumedTimestamp))
        assertEquals("ERROR",snapshot().getString("status"))
        assertEquals(1,snapshot().getInt("count"))
        assertFalse(sensors.hasListener(resumed))
    }

    @Test fun inAppCorruptCheckpointRecoversFromUnityTotal() {
        val checkpoint=File(app.filesDir,"platform/practice-walk/counts.json")
        assertTrue(checkpoint.parentFile!!.mkdirs())
        checkpoint.writeText("{broken")
        val started=JSONObject(PracticeWalkRepository.start(app,id,start,7,false,inAppOnly=true))
        assertEquals("AVAILABLE",started.getString("status"))
        assertEquals(7,started.getInt("count"))
        PracticeWalkRepository.reset()
        assertEquals(7,snapshot().getInt("count"))
    }

    @Test fun brokenCheckpointRecordDoesNotEraseValidRows() {
        val checkpoint=File(app.filesDir,"platform/practice-walk/counts.json")
        assertTrue(checkpoint.parentFile!!.mkdirs())
        checkpoint.writeText(JSONObject().put("epoch",NativeLocalReset.epoch(app))
            .put("sessions",org.json.JSONArray()
                .put(JSONObject().put("sessionId","broken").put("start",start).put("count",99))
                .put(JSONObject().put("sessionId",id).put("start",start).put("count",8))).toString())
        assertEquals(8,snapshot().getInt("count"))
    }

    @Test fun bridgeSwitchToMockStopsAlreadyRunningLiveTracker() {
        begin(); val token=register()
        val activity=Robolectric.buildActivity(Activity::class.java).create().get()
        AndroidPlatformBridge.initialize(activity,"synthetic","MOCK")
        assertFalse(PracticeWalkRepository.event(app,token,1f,SystemClock.elapsedRealtimeNanos()+1))
        val refused=JSONObject(AndroidPlatformBridge.startPracticeWalk(id,start,0,false))
        assertEquals("UNSUPPORTED",refused.getString("status")); assertEquals(id,refused.getString("sessionId"))
        assertEquals(0,snapshot().getInt("count"))
    }
}
