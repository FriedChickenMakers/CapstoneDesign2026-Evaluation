package com.capstonedesign2026.platform

import android.content.Context
import androidx.test.core.app.ApplicationProvider
import androidx.work.Configuration
import androidx.work.testing.SynchronousExecutor
import androidx.work.testing.WorkManagerTestInitHelper
import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config

/** Saved reminder windows only; no live health provider, notification grant or user save. */
@RunWith(RobolectricTestRunner::class)
@Config(sdk=[33,35])
class MissionRewardRolloverTest {
    private lateinit var context: Context
    private val yesterday = WalkingAchievementPolicy.Window("synthetic-m15", 1_700_000_000_000L, 3000, 0, 1_700_086_400_000L, true)
    private val today get() = yesterday.copy(startEpochMs=yesterday.endEpochMs, endEpochMs=yesterday.endEpochMs+86_400_000)
    @Before fun setup() {
        context=ApplicationProvider.getApplicationContext()
        WorkManagerTestInitHelper.initializeTestWorkManager(context, Configuration.Builder().setExecutor(SynchronousExecutor()).build())
    }
    private fun schedule(window: WalkingAchievementPolicy.Window) {
        assertEquals("AVAILABLE", JSONObject(MissionRewardNotifications.schedule(context, window.sessionId, window.startEpochMs,
            window.goalSteps, window.virtualSteps, window.endEpochMs, window.aggregate)).getString("status"))
    }
    @Test fun rescheduledDayRejectsThePreviousWorkersLateAchievement() {
        schedule(yesterday)
        schedule(today)
        assertEquals(today, MissionRewardNotifications.active(context))
        assertFalse(MissionRewardNotifications.recordReady(context, today.sessionId, 9000, "HEALTH_CONNECT_AGGREGATE", yesterday))
        assertFalse(MissionRewardNotifications.hasReady(context, today.sessionId))
        assertTrue(MissionRewardNotifications.recordReady(context, today.sessionId, 3200, "HEALTH_CONNECT_AGGREGATE", today))
        val receipt = JSONObject(MissionRewardNotifications.achievement(context))
        assertEquals(today.startEpochMs, receipt.getLong("startEpochMs"))
        assertEquals(3200L, receipt.getLong("steps"))
    }
    @Test fun repeatedResumeKeepsEarnedEvidenceAndAcknowledgementRejectsLateWorker() {
        schedule(yesterday)
        assertTrue(MissionRewardNotifications.recordReady(context, yesterday.sessionId, 3100, "HEALTH_CONNECT_AGGREGATE", yesterday))
        val receipt = MissionRewardNotifications.achievement(context)
        repeat(3) { schedule(yesterday) }
        assertEquals(receipt, MissionRewardNotifications.achievement(context))
        repeat(2) { MissionRewardNotifications.acknowledge(context, yesterday.sessionId) }
        assertNull(MissionRewardNotifications.active(context))
        assertFalse(MissionRewardNotifications.recordReady(context, yesterday.sessionId, 3100, "HEALTH_CONNECT_AGGREGATE", yesterday))
    }
}
