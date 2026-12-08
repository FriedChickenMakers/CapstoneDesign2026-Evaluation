package com.capstonedesign2026.platform

import android.annotation.TargetApi
import android.app.ActivityManager
import android.app.ApplicationExitInfo
import android.content.Context
import android.os.Build
import android.os.Process
import org.json.JSONObject

/** Bounded process-death diagnostics. The Android trace and description are never read. */
@TargetApi(Build.VERSION_CODES.R)
internal object ProcessExitDiagnostics {
    private const val MAX_RESULTS = 16
    private const val STAMP_MAGIC = "CE1"
    private val safeField = Regex("[A-Za-z0-9._-]{1,80}")

    private fun safe(value: String?, max: Int) = value.orEmpty()
        .replace(Regex("[^A-Za-z0-9._-]"), "_").take(max).ifEmpty { "unknown" }

    /** The platform allows 128 bytes. Only a version/build and QA/API flags are stamped. */
    fun stamp(appVersion: String, metadata: JSONObject): String {
        val qa = if (metadata.optBoolean("qa")) 1 else 0
        val debug = if (metadata.optBoolean("debug")) 1 else 0
        val api = Build.VERSION.SDK_INT.coerceIn(0, 200)
        return "$STAMP_MAGIC|$qa|$debug|$api|${safe(appVersion, 48)}|${safe(metadata.optString("build_id"), 64)}"
    }

    fun setStamp(context: Context, stamp: String?): Boolean {
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.R) return false
        return try {
            val manager = context.getSystemService(ActivityManager::class.java) ?: return false
            manager.setProcessStateSummary(stamp?.toByteArray(Charsets.US_ASCII))
            true
        } catch (_: RuntimeException) { false } // Android can throttle a rapid update.
    }

    private data class HistoricalContext(
        val appVersion: String = "unknown",
        val build: String = "unknown",
        val api: Int = 0,
        val qa: Boolean = false,
        val debug: Boolean = false,
        val classified: Boolean = false
    ) {
        fun json() = JSONObject().put("version", 2).put("classified", classified)
            .put("qa", qa).put("debug", debug).put("visit_id", "")
            .put("source_notification_id", "").put("build_id", build).put("os_api", api)
    }

    private fun historicalContext(summary: ByteArray?): HistoricalContext {
        if (summary == null || summary.size > 128) return HistoricalContext()
        val fields = summary.toString(Charsets.US_ASCII).split('|')
        if (fields.size != 6 || fields[0] != STAMP_MAGIC || fields[1] !in setOf("0", "1") ||
            fields[2] !in setOf("0", "1") || fields[1] == "1" && fields[2] != "1" ||
            fields[4].length > 48 || fields[5].length > 64 ||
            !fields[4].matches(safeField) || !fields[5].matches(safeField)) return HistoricalContext()
        val api = fields[3].toIntOrNull()?.takeIf { it in Build.VERSION_CODES.R..200 }
            ?: return HistoricalContext()
        return HistoricalContext(fields[4], fields[5], api, fields[1] == "1", fields[2] == "1", true)
    }

    private fun exitReason(reason: Int): String? = when (reason) {
        ApplicationExitInfo.REASON_CRASH -> "jvm_crash"
        ApplicationExitInfo.REASON_CRASH_NATIVE -> "native_crash"
        ApplicationExitInfo.REASON_ANR -> "anr"
        ApplicationExitInfo.REASON_INITIALIZATION_FAILURE -> "initialization_failure"
        ApplicationExitInfo.REASON_LOW_MEMORY -> "low_memory"
        ApplicationExitInfo.REASON_EXCESSIVE_RESOURCE_USAGE -> "excessive_resource_usage"
        else -> null
    }

    fun records(context: Context, collection: String, since: Long, now: Long, dataset: String): List<MeasurementRecord> {
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.R) return emptyList()
        val manager = context.getSystemService(ActivityManager::class.java) ?: return emptyList()
        val packageName = context.packageName
        val ownUid = Process.myUid()
        val model = safe(Build.MODEL, 48)
        return manager.getHistoricalProcessExitReasons(packageName, 0, MAX_RESULTS).mapNotNull { exit ->
            val at = exit.timestamp
            if (at <= since || at < now - MeasurementBuffer.RETENTION || at > now ||
                exit.packageUid != ownUid || exit.realUid != ownUid) return@mapNotNull null
            val reason = exitReason(exit.reason) ?: return@mapNotNull null
            val process = exit.processName
            val role = when (process) {
                packageName -> "main"
                "$packageName:sensor" -> "sensor"
                "$packageName:daily_sensor" -> "daily_sensor"
                else -> if (process?.startsWith("$packageName:") == true) "other" else return@mapNotNull null
            }
            val historical = historicalContext(exit.processStateSummary)
            val status = exit.status.takeIf { it in 0..255 } ?: -1
            val details = JSONObject().put("exit_reason", reason).put("process_role", role)
                .put("status", status).put("device_model", model)
            MeasurementRecord(MeasurementTelemetry.key("$collection:process-exit:$at:${exit.pid}:${exit.reason}"),
                kind = "app_process_exit", occurred = at, appVersion = historical.appVersion, dataset = dataset,
                telemetry = historical.json().toString(), details = details.toString())
        }.sortedBy { it.occurred }
    }
}
