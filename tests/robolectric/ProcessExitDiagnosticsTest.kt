package com.capstonedesign2026.platform

import android.app.ActivityManager
import android.app.ApplicationExitInfo
import android.content.Context
import android.os.Process
import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import org.robolectric.shadows.ShadowActivityManager.ApplicationExitInfoBuilder
import org.robolectric.shadows.ShadowSystemClock
import java.time.Duration

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [33], shadows = [AtomicFileRenameShadow::class])
class ProcessExitDiagnosticsTest {
    private val context get() = RuntimeEnvironment.getApplication() as Context
    private val binding = "a".repeat(64)

    private fun snapshot() = JSONObject(MeasurementTelemetry.batch(context, binding))
    private fun collect(key: String = binding) =
        JSONObject(MeasurementTelemetry.collectProcessExits(context, key)).getBoolean("ok")

    @Before fun setup() {
        MeasurementTelemetry.configure(context, "", false, 0)
        MeasurementTelemetry.dataset = "synthetic"
    }

    private fun add(reason: Int, at: Long, pid: Int, suffix: String = "", summary: String? = null) {
        val uid = Process.myUid()
        val record = ApplicationExitInfoBuilder.newBuilder().setProcessName(context.packageName + suffix)
            .setPid(pid).setPackageUid(uid).setRealUid(uid).setDefiningUid(uid)
            .setReason(reason).setStatus(11).setTimestamp(at)
            .setDescription("must-not-leave-device")
            .apply { if (summary != null) setProcessStateSummary(summary.toByteArray(Charsets.US_ASCII)) }.build()
        shadowOf(context.getSystemService(ActivityManager::class.java)).addApplicationExitInfo(record)
    }

    @Test fun capabilityCutoffAndConsentExcludeHistoricalDeaths() {
        val now = System.currentTimeMillis()
        assertFalse(collect())
        assertTrue(JSONObject(MeasurementTelemetry.configure(context, binding, true, now - 10)).getBoolean("ok"))
        assertFalse(collect("b".repeat(64)))
        add(ApplicationExitInfo.REASON_CRASH, now - 1, 101)
        assertTrue(collect())
        ShadowSystemClock.advanceBy(Duration.ofMinutes(2))
        assertTrue(collect())
        assertEquals(0, snapshot().getJSONArray("events").length())
    }

    @Test fun eligibleEventsUseHistoricalClassificationAndDeduplicateAcrossAcknowledgement() {
        val before = System.currentTimeMillis()
        assertTrue(JSONObject(MeasurementTelemetry.configure(context, binding, true, before - 1)).getBoolean("ok"))
        assertTrue(collect())
        ShadowSystemClock.advanceBy(Duration.ofMinutes(2))
        val at = System.currentTimeMillis()
        val stamp = ProcessExitDiagnostics.stamp("2.1-previous",
            JSONObject().put("qa", true).put("debug", true).put("build_id", "previous-build"))
        add(ApplicationExitInfo.REASON_CRASH_NATIVE, at, 201, summary = stamp)
        add(ApplicationExitInfo.REASON_CRASH_NATIVE, at, 201, summary = stamp)
        add(ApplicationExitInfo.REASON_ANR, at, 202, ":sensor")
        add(ApplicationExitInfo.REASON_USER_REQUESTED, at, 203)
        assertTrue(collect())

        val batch = snapshot()
        val events = batch.getJSONArray("events")
        assertEquals(2, events.length())
        val rows = (0 until events.length()).map { events.getJSONObject(it) }
        val stamped = rows.first { it.getJSONObject("details").getString("exit_reason") == "native_crash" }
        val unstamped = rows.first { it.getJSONObject("details").getString("exit_reason") == "anr" }
        assertEquals("2.1-previous", stamped.getString("app_version"))
        assertTrue(stamped.getJSONObject("telemetry").getBoolean("qa"))
        assertEquals("unknown", unstamped.getString("app_version"))
        assertFalse(unstamped.getJSONObject("telemetry").getBoolean("classified"))
        assertEquals("sensor", unstamped.getJSONObject("details").getString("process_role"))
        assertFalse(events.toString().contains("must-not-leave-device"))
        assertTrue(rows.all { row ->
            row.getJSONObject("details").keys().asSequence().toSet() ==
                setOf("exit_reason", "process_role", "status", "device_model")
        })
        val ids = JSONArray(rows.map { it.getString("event_id") }).toString()
        assertTrue(JSONObject(MeasurementTelemetry.acknowledge(context, binding,
            batch.getString("collection_id"), ids, ids)).getBoolean("ok"))
        ShadowSystemClock.advanceBy(Duration.ofMinutes(2))
        assertTrue(collect())
        assertEquals(0, snapshot().getJSONArray("events").length())
    }
}
