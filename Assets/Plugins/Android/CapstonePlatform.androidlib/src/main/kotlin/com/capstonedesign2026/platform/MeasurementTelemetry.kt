package com.capstonedesign2026.platform

import android.content.Context
import android.os.Build
import android.os.SystemClock
import android.provider.Settings
import android.util.AtomicFile
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.security.MessageDigest
import java.time.Instant
import java.time.ZoneId
import java.util.UUID

/** App-private research outbox. Default OFF; only explicit version-2 consent enables it. */
internal object MeasurementTelemetry {
    internal var dataset = "live" // Only isolated instrumentation may set "synthetic".
    private const val focusBasicSkipPolicy = "focus-additional-history-preference-skip-v3"
    private const val focusCalendarPolicy = "focus-additional-calendar-v1"
    private val focusPolicies = setOf("focus-additional-history-v1", "focus-additional-history-preference-v2", focusBasicSkipPolicy, focusCalendarPolicy)
    private val focusReasons = setOf("saved-preference", "participation-history", "catalog-default-no-history", "resume-active-activity",
        "focus-method-preference", "focus-frequency-more", "focus-frequency-less")
    private val focusBasicSkipReasons = (focusReasons - "resume-active-activity").map { "$it+basic-skip" }.toSet()
    private var buffer: MeasurementBuffer? = null
    private var location = ""
    private var error = false
    private var suspended = false
    private var processExitCollection = ""
    private var processExitSince = 0L
    private var nextProcessExitScan = 0L
    private var processExitStamp: String? = null
    private fun stateFile(context: Context) = File(context.filesDir, "measurement-outbox.json")
    private fun healthFile(context: Context) = File(context.filesDir, "measurement-health.json")
    private fun processExitFile(context: Context) = File(context.filesDir, "measurement-process-exit.json")
    private fun writeAtomic(file: File, value: String) {
        val atomic = AtomicFile(file)
        val stream = atomic.startWrite()
        try { stream.write(value.toByteArray(Charsets.UTF_8)); atomic.finishWrite(stream) }
        catch (failure: Exception) { atomic.failWrite(stream); throw failure }
        check(atomic.openRead().use { it.readBytes().toString(Charsets.UTF_8) } == value) { "Measurement write verification failed" }
    }
    private fun health(context: Context, collection: String, phase: String) =
        writeAtomic(healthFile(context), JSONObject().put("collection", collection).put("phase", phase).toString())
    private fun healthIsClean(context: Context, collection: String): Boolean = try {
        val j = JSONObject(AtomicFile(healthFile(context)).openRead().use { it.readBytes().toString(Charsets.UTF_8) })
        j.getString("collection") == collection && j.getString("phase") == "clean"
    } catch (_: Exception) { false }
    private fun stateJson(state: MeasurementState) = JSONObject().put("schema", 1).put("binding", state.binding)
        .put("collection", state.collection).put("since", state.since).put("enabled", state.enabled)
        .put("dropped", state.dropped).put("expired", state.expired)
        .put("events", JSONArray().apply { state.events.forEach { put(recordJson(it)) } })
        .put("receipts", JSONObject(state.receipts)).toString()
    private fun latchError(context: Context) {
        error = true
        val current = buffer?.takeIf { location == stateFile(context).path }?.state
        if (current?.enabled == true) try { health(context, current.collection, "failed") } catch (_: Exception) { }
    }
    private fun id() = UUID.randomUUID().toString().replace("-", "")
    internal fun key(value: String) = MessageDigest.getInstance("SHA-256").digest(value.toByteArray())
        .joinToString("") { "%02x".format(it) }.take(32)
    private fun recordJson(r: MeasurementRecord) = JSONObject().put("event_id", r.eventId)
        .put("notification_id", r.notificationId).put("session_key", r.sessionKey).put("kind", r.kind)
        .put("occurred_utc_ms", r.occurred).put("elapsed_ms", r.elapsed).put("boot_count", r.boot)
        .put("utc_offset_minutes", r.offset).put("scheduled_utc_ms", r.scheduled).put("policy_id", r.policy)
        .put("preferred_minute", r.preferred).put("effective_minute", r.effective).put("learned_samples", r.samples)
        .put("reason", r.reason).put("activity_id", r.activity).put("app_version", r.appVersion).put("dataset", r.dataset)
        .apply { r.telemetry?.let { put("telemetry",JSONObject(it)) }; r.details?.let { put("details",JSONObject(it)) } }
        .apply { if (r.kind.startsWith("focus_recommendation_")) put("decision_id", r.decisionId).put("recommended_activity_id", r.recommendedActivity) }
    private fun readRecord(j: JSONObject) = MeasurementRecord(j.getString("event_id"), j.getString("notification_id"),
        j.getString("session_key"), j.getString("kind"), j.getLong("occurred_utc_ms"), j.getLong("elapsed_ms"),
        j.getInt("boot_count"), j.getInt("utc_offset_minutes"), j.getLong("scheduled_utc_ms"), j.getString("policy_id"),
        j.getInt("preferred_minute"), j.getInt("effective_minute"), j.getInt("learned_samples"), j.getString("reason"),
        j.getString("activity_id"), j.getString("app_version"), j.getString("dataset"), j.optString("decision_id", ""), j.optString("recommended_activity_id", ""), j.optJSONObject("telemetry")?.toString(), j.optJSONObject("details")?.toString())
    private fun get(context: Context): MeasurementBuffer {
        val file = stateFile(context)
        if (buffer != null && location == file.path) return buffer!!
        error = false
        val atomic = AtomicFile(file)
        var savedCollection = ""
        val store = object : MeasurementStore {
            override fun load(): MeasurementState {
                if (!file.exists() && !File(file.path + ".bak").exists()) return MeasurementState()
                val j = JSONObject(atomic.openRead().use { it.readBytes().toString(Charsets.UTF_8) })
                require(j.getInt("schema") == 1)
                val events = j.getJSONArray("events"); val receipts = j.getJSONObject("receipts")
                require(events.length() <= MeasurementBuffer.CAPACITY && receipts.length() <= MeasurementBuffer.RECEIPTS)
                val state = MeasurementState(j.getString("binding"), j.getString("collection"), j.getLong("since"), j.getBoolean("enabled"),
                    (0 until events.length()).map { readRecord(events.getJSONObject(it)) },
                    receipts.keys().asSequence().associateWith { receipts.getLong(it) }, j.getLong("dropped"), j.getLong("expired"))
                savedCollection = state.collection
                // A killed write leaves pending; an old/missing journal cannot prove
                // that this collection avoided an unreported write failure.
                if (state.enabled && !healthIsClean(context, state.collection)) error = true
                return state
            }
            override fun save(state: MeasurementState) {
                val newCollection = state.enabled && state.collection != savedCollection
                val hadError = error && !newCollection
                try {
                    if (state.enabled) health(context, state.collection, if (hadError) "failed" else "pending")
                    writeAtomic(file, stateJson(state))
                    savedCollection = state.collection
                    error = hadError
                } catch (failure: Exception) {
                    error = true
                    if (state.enabled) try { health(context, state.collection, "failed") } catch (_: Exception) { }
                    throw failure
                }
                // If clearing the journal fails after the outbox committed, preserve
                // the new in-memory state too. Pending/failed remains conservative.
                if (state.enabled && !hadError) try { health(context, state.collection, "clean") }
                catch (_: Exception) {
                    error = true
                    try { health(context, state.collection, "failed") } catch (_: Exception) { }
                }
            }
        }
        return MeasurementBuffer(store, ::id).also { buffer = it; location = file.path }
    }
    private fun version(context: Context): String = (context.packageManager.getPackageInfo(context.packageName, 0).versionName ?: "unknown")
        .replace(Regex("[^A-Za-z0-9._-]"), "_").take(48)
    private fun base(context: Context, kind: String, at: Long) = MeasurementRecord(id(), kind = kind, occurred = at,
        elapsed = SystemClock.elapsedRealtime(), boot = Settings.Global.getInt(context.contentResolver, Settings.Global.BOOT_COUNT, -1),
        offset = Instant.ofEpochMilli(at).atZone(ZoneId.systemDefault()).offset.totalSeconds / 60,
        appVersion = version(context), dataset = dataset, telemetry = DebugTelemetry.context(context).toString())

    private fun clearProcessExitState(context: Context) {
        if (processExitStamp != null) ProcessExitDiagnostics.setStamp(context, null)
        processExitCollection = ""; processExitSince = 0; nextProcessExitScan = 0; processExitStamp = null
    }

    /** Can be called after a successful QA/debug toggle to stamp the historical classification. */
    fun refreshProcessExitStamp(context: Context) = synchronized(this) {
        if (suspended || processExitCollection.isEmpty() || buffer?.state?.collection != processExitCollection)
            return@synchronized
        try {
            val desired = ProcessExitDiagnostics.stamp(version(context), DebugTelemetry.context(context))
            if (desired != processExitStamp && ProcessExitDiagnostics.setStamp(context, desired))
                processExitStamp = desired
        } catch (_: Exception) { /* An unstamped process remains eligible with unknown classification. */ }
    }

    /** Invoked only after the app verifies the enrolled server supports this event. */
    fun collectProcessExits(context: Context, binding: String): String = synchronized(this) {
        val failed = "{\"ok\":false}"
        val done = "{\"ok\":true}"
        if (suspended || NativeLocalReset.pending(context)) return@synchronized failed
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.R) return@synchronized done
        val b = try { get(context) } catch (_: Exception) { latchError(context); return@synchronized failed }
        val state = b.state
        if (!state.enabled || binding != state.binding) return@synchronized failed
        val now = System.currentTimeMillis()
        if (processExitCollection != state.collection) {
            val file = processExitFile(context)
            val previous = try {
                val saved = JSONObject(AtomicFile(file).openRead().use { it.readBytes().toString(Charsets.UTF_8) })
                saved.optLong("since").takeIf { saved.optString("collection") == state.collection && it >= state.since }
            } catch (_: Exception) { null }
            val since = previous ?: maxOf(now, state.since)
            if (previous == null) try {
                // Commit a new consent-bound cutoff before inspecting any history.
                writeAtomic(file, JSONObject().put("collection", state.collection).put("since", since).toString())
            } catch (_: Exception) { return@synchronized failed }
            processExitCollection = state.collection
            processExitSince = since
            nextProcessExitScan = 0
        }
        refreshProcessExitStamp(context)
        val elapsed = SystemClock.elapsedRealtime()
        if (elapsed < nextProcessExitScan) return@synchronized done
        nextProcessExitScan = elapsed + 60_000
        val records = try { ProcessExitDiagnostics.records(context, state.collection, processExitSince, now, dataset) }
        catch (_: RuntimeException) { return@synchronized failed }
        val unseen = records.distinctBy { it.eventId }.filterNot { it.eventId in b.state.receipts }
        if (unseen.isEmpty()) return@synchronized done
        try {
            for (record in unseen) {
                if (b.state.events.size >= MeasurementBuffer.CAPACITY || b.state.receipts.size >= MeasurementBuffer.RECEIPTS)
                    break // Keep existing evidence and retry while Android still retains this exit.
                b.add(record, now)
            }
            MeasurementUpload.schedule(context)
            done
        } catch (_: Exception) { latchError(context); failed }
    }

    /** Called only after the application's durable reset transaction has started.
     * AtomicFile.openRead restores legacy .bak, so delete every generation instead
     * of decoding/replacing a possibly corrupt outbox via the withdrawal protocol. */
    fun resetLocalData(context: Context) = synchronized(this) {
        MeasurementUpload.cancel(context)
        suspended=true; buffer=null; location=""; error=false
        clearProcessExitState(context)
        listOf(stateFile(context),healthFile(context),processExitFile(context)).forEach { file ->
            AtomicFile(file).delete()
            listOf("", ".bak", ".new", ".tmp").forEach { suffix ->
                val part=File(file.path+suffix)
                check(!part.exists() || part.delete()) { "Measurement record could not be removed" }
            }
        }
    }
    /** Registration is temporarily unavailable: pause without erasing evidence.
     * A confirmed configure of the same binding resumes the same collection. */
    fun suspend(): String = synchronized(this) {
        suspended = true
        "{\"ok\":true}"
    }
    fun configure(context: Context, binding: String, enabled: Boolean, since: Long): String = synchronized(this) {
        if(enabled && NativeLocalReset.pending(context))return@synchronized "{\"ok\":false}"
        if (!enabled) suspended = true // Stop in memory even if the disk rejects withdrawal.
        try {
            if (!enabled) {
                // Withdrawal must work even when a previous outbox cannot be decoded.
                // Replace and read back the canonical disabled state before acknowledging.
                writeAtomic(stateFile(context), stateJson(MeasurementState()))
                AtomicFile(healthFile(context)).delete()
                check(listOf("", ".bak", ".new").none { File(healthFile(context).path + it).exists() })
                clearProcessExitState(context)
                AtomicFile(processExitFile(context)).delete()
                check(listOf("", ".bak", ".new").none { File(processExitFile(context).path + it).exists() })
                buffer = null; location = ""; error = false
            } else get(context).configure(binding, true, since)
            suspended = !enabled
            if (enabled) MeasurementUpload.schedule(context) else MeasurementUpload.cancel(context)
            JSONObject().put("ok", true).toString()
        } catch (_: Exception) { latchError(context); JSONObject().put("ok", false).toString() }
    }
    // Tickets are internal notification metadata, never study credentials. A changed
    // consent epoch makes already displayed notifications ineligible for later collection.
    fun ticket(context: Context, identity: String, scheduled: Long, policy: String, preferred: Int, effective: Int, samples: Int): String = synchronized(this) {
        try {
            val state = get(context).state
            if (suspended || !state.enabled) return ""
            JSONObject().put("telemetry",DebugTelemetry.context(context)).put("id", key(state.collection + identity)).put("collection", state.collection)
                .put("scheduled", scheduled).put("policy", policy).put("preferred", preferred)
                .put("effective", effective).put("samples", samples).toString()
        } catch (_: Exception) { latchError(context); "" }
    }
    fun notification(context: Context, ticket: String, kind: String, at: Long, reason: String = "none") = synchronized(this) {
        if (ticket.isBlank()) return@synchronized
        try {
            val b = get(context); val t = JSONObject(ticket)
            if (suspended || !b.state.enabled || b.state.collection != t.getString("collection")) return@synchronized
            val nid = t.getString("id")
            if(kind=="notification_opened")DebugTelemetry.opened(nid)
            // First accepted post/click wins. Retry/duplicate taps do not alter its timestamp.
            val r = base(context, kind, at).copy(eventId = key(nid + kind + reason), notificationId = nid,
                scheduled = t.getLong("scheduled"), policy = t.getString("policy"), preferred = t.getInt("preferred"),
                effective = t.getInt("effective"), samples = t.getInt("samples"), reason = reason,
                telemetry = if(t.has("telemetry"))DebugTelemetry.context(context).toString() else null)
            b.add(r, at)
            MeasurementUpload.schedule(context)
        } catch (_: Exception) { latchError(context) }
    }
    fun activity(context: Context, kind: String, sessionKey: String, activity: String, at: Long, offset: Int): String = synchronized(this) {
        try {
            if (suspended) return "{\"ok\":false}"
            require(kind in setOf("activity_selected", "activity_started", "activity_completed", "activity_ended"))
            require(sessionKey.matches(Regex("[a-f0-9]{32}")) && activity.matches(Regex("(?:course:MBCT(?:2W|4W)?[0-9]{2}|course:P(?:0[1-9]|1[0-9]|2[0-8])|free-mission:M(?:0[1-9]|1[0-7]))")))
            val b = get(context)
            val r = base(context, kind, at).copy(eventId = key(b.state.collection + sessionKey + kind), sessionKey = sessionKey,
                activity = activity, elapsed = -1, boot = -1, offset = offset, telemetry = null) // recovered wall time, never fabricated monotonic time
            val added = b.add(r, System.currentTimeMillis())
            if (added) MeasurementUpload.schedule(context)
            JSONObject().put("ok", added).toString()
        } catch (_: Exception) { latchError(context); "{\"ok\":false}" }
    }
    // Separate from the legacy four-feature model. Catalog IDs and fixed policy/reason
    // codes only; the recommended activity can differ from the actual selection.
    fun focusRecommendation(context: Context, kind: String, decision: String, session: String,
                            recommended: String, actual: String, policy: String, reason: String,
                            at: Long, offset: Int, metadata: String? = null): String = synchronized(this) {
        fun failed(reason: String) = JSONObject().put("ok", false).put("failure", reason).toString()
        if (suspended) return failed("suspended")
        try {
            require(kind in setOf("focus_recommendation_shown", "focus_recommendation_selected", "focus_recommendation_started", "focus_recommendation_completed", "focus_recommendation_ended"))
            require(decision.matches(Regex("[a-f0-9]{32}")))
            val catalog = Regex("free-mission:M(?:0[1-9]|1[0-7])")
            require(recommended.matches(catalog))
            require(policy in focusPolicies)
            // Only v3 attributes a basic-skip penalty; legacy snapshots retain their contract.
            require(if (policy == focusCalendarPolicy) reason == "calendar-rotation"
                else reason in focusReasons || (policy == focusBasicSkipPolicy && reason in focusBasicSkipReasons))
            val shown = kind == "focus_recommendation_shown"
            require(if (shown) session.isEmpty() && actual == recommended else session.matches(Regex("[a-f0-9]{32}")) && actual.matches(catalog))
            require(offset in -840..840)
        } catch (_: IllegalArgumentException) {
            latchError(context)
            return failed("invalid")
        }
        try {
            val b = get(context)
            val now = System.currentTimeMillis()
            if (!b.state.enabled) return failed("disabled")
            if (at < b.state.since || at < now - MeasurementBuffer.RETENTION) return failed("outside-window")
            if (at > now + 300000) return failed("clock-ahead")
            val r = base(context, kind, at).copy(eventId = key(b.state.collection + decision + session + kind),
                sessionKey = session, decisionId = decision, recommendedActivity = recommended, activity = actual,
                policy = policy, reason = reason, elapsed = -1, boot = -1, offset = offset, telemetry=metadata)
            if (b.add(r, now)) { MeasurementUpload.schedule(context); "{\"ok\":true}" } else failed("capacity")
        } catch (_: Exception) { latchError(context); failed("storage") }
    }

    /** One random visit key per process start / foreground return after >=30s.
     * No screen names, typed text, hardware IDs or health values are collected. */
    fun appSession(context: Context, session: String, studyMetadata: String? = null): String = synchronized(this) {
        fun failed(reason: String) = JSONObject().put("ok", false).put("failure", reason).toString()
        try {
            if (suspended || NativeLocalReset.pending(context)) return failed("suspended")
            if (!session.matches(Regex("[a-f0-9]{32}"))) return failed("invalid")
            val b = get(context)
            val now = System.currentTimeMillis()
            if (!b.state.enabled) return failed("disabled")
            if (now < b.state.since) return failed("outside-window")
            val kind = if (studyMetadata == null) "app_session_started" else "study_app_session_started"
            val study = if (studyMetadata == null) "" else {
                val data = try { JSONObject(studyMetadata) } catch (_: Exception) { return failed("invalid") }
                val id = data.optString("study_id")
                val debug = DebugTelemetry.context(context)
                if (studyMetadata.length > 2048 || data.optInt("version") != 3 ||
                    !id.matches(Regex("[A-Za-z0-9._-]{1,48}")) ||
                    data.optString("study_arm") !in setOf("control", "personalized") ||
                    !data.optBoolean("classified") || data.optBoolean("qa") || data.optBoolean("debug") ||
                    debug.optBoolean("qa") || debug.optBoolean("debug")) return failed("invalid")
                ":$id"
            }
            val original = base(context, kind, now)
            val record = original.copy(eventId = key(b.state.collection + session + kind + study),
                sessionKey = session, telemetry = studyMetadata ?: original.telemetry)
            val added = b.add(record, now)
            if (added) MeasurementUpload.schedule(context)
            if (added) "{\"ok\":true}" else failed("capacity")
        } catch (_: Exception) { latchError(context); failed("storage") }
    }

    fun detailed(context: Context, kind: String, session: String, activity: String, at: Long, offset: Int,
                 metadata: String, details: String, discriminator: String): String = synchronized(this) {
        try {
            if(suspended || NativeLocalReset.pending(context))return "{\"ok\":false}"
            require(kind in setOf("activity_selected","activity_started","activity_completed","activity_ended","practice_step","ui_layout"))
            require(session.matches(Regex("[a-f0-9]{32}")) && discriminator.matches(Regex("[A-Za-z0-9._-]{0,80}")))
            require(metadata.length<=2048 && details.length<=8192)
            val t=JSONObject(metadata); val d=JSONObject(details)
            // A sandbox transition can be replayed after the QA switch changes.
            // Only its original capture may authorize a demo record in the outbox.
            if (d.optString("entry_source") == "demo" &&
                !(t.optBoolean("classified") && t.optBoolean("debug") && t.optBoolean("qa"))) {
                return "{\"ok\":true}"
            }
            if(kind=="ui_layout")require(t.getBoolean("qa") && DebugTelemetry.context(context).getBoolean("qa"))
            val b=get(context)
            val r=base(context,kind,at).copy(eventId=key(b.state.collection+session+kind+discriminator),
                sessionKey=session,activity=activity,elapsed=if(kind=="ui_layout")SystemClock.elapsedRealtime() else -1,
                boot=if(kind=="ui_layout")Settings.Global.getInt(context.contentResolver,Settings.Global.BOOT_COUNT,-1) else -1,
                offset=offset,telemetry=t.toString(),details=d.toString())
            val added=b.add(r,System.currentTimeMillis())
            if(added)MeasurementUpload.schedule(context)
            JSONObject().put("ok",added).toString()
        } catch (_:Exception){latchError(context);"{\"ok\":false}"}
    }

    fun batch(context: Context, binding: String): String = synchronized(this) {
        try {
            val b = get(context)
            if (suspended || !b.state.enabled || b.state.binding != binding) return "{}"
            val snapshot = b.batchSnapshot(System.currentTimeMillis())
            var bytes=1024
            val sending=snapshot.events.takeWhile { record ->
                bytes+=recordJson(record).toString().toByteArray(Charsets.UTF_8).size+1
                bytes<=96*1024
            }
            JSONObject().put("schema_version", 2).put("consent_version", 2).put("collection_id", b.state.collection)
                .put("dropped_attempts", b.state.dropped).put("expired_events", b.state.expired).put("storage_error", error)
                .put("complete_through_utc_ms", if(sending.size==snapshot.events.size)snapshot.completeThrough else 0)
                .put("transport",DebugTelemetry.quality(context,b.state,System.currentTimeMillis()))
                .put("events", JSONArray().apply { sending.forEach { put(recordJson(it)) } }).toString()
        } catch (_: Exception) { latchError(context); "{}" }
    }
    fun acknowledge(context: Context, binding: String, collection: String, accepted: String, sent: String): String = synchronized(this) {
        if(suspended || NativeLocalReset.pending(context))return@synchronized "{\"ok\":false}"
        try {
            fun ids(s: String): Set<String> { val a = JSONArray(s); return (0 until a.length()).map { a.getString(it) }.toSet() }
            get(context).acknowledge(binding, collection, ids(accepted), ids(sent)); "{\"ok\":true}"
        } catch (_: Exception) { latchError(context); "{\"ok\":false}" }
    }
}
