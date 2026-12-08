package com.capstonedesign2026.platform

internal enum class HealthPermissionNext { COMPLETE, OPEN_SETTINGS, SHOW_SETTINGS, REQUEST }

/** Select the next screen from current grants, never from a cached UI status alone. */
internal object HealthPermissionPolicy {
    fun next(missingCount: Int, automatic: Boolean, rewardReminder: Boolean,
             completedPreviously: Boolean, fromResult: Boolean): HealthPermissionNext = when {
        missingCount == 0 && !automatic && !rewardReminder && !fromResult -> HealthPermissionNext.OPEN_SETTINGS
        missingCount == 0 -> HealthPermissionNext.COMPLETE
        fromResult || (automatic && completedPreviously) -> HealthPermissionNext.SHOW_SETTINGS
        else -> HealthPermissionNext.REQUEST
    }
}
