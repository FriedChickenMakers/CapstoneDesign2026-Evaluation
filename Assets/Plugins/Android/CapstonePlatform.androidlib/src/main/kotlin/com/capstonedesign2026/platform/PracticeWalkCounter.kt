package com.capstonedesign2026.platform

/** One authoritative sensor per registration; detector and counter readings are never added. */
internal data class PracticeWalkCounter(
    var count: Long = 0,
    var sensorType: String = "",
    var boot: String = "",
    var baseline: Long = -1,
    var lastTimestamp: Long = -1,
    var acceptingSince: Long = 0,
) {
    companion object { const val GOAL = 30L; const val DETECTOR = "STEP_DETECTOR"; const val COUNTER = "STEP_COUNTER" }

    fun register(type: String, currentBoot: String, elapsedNanos: Long, saved: Long = count,
        resetBaseline: Boolean = false) {
        count = maxOf(count, saved.coerceIn(0, GOAL))
        if (type != sensorType || currentBoot != boot) {
            baseline = -1; lastTimestamp = -1
        }
        if (resetBaseline) baseline = -1
        sensorType = type; boot = currentBoot; acceptingSince = elapsedNanos
    }

    fun observeInApp(value: Float, timestamp: Long): Boolean {
        if (timestamp >= acceptingSince) return observe(value, timestamp)
        // Android may immediately deliver the last cumulative reading. It may
        // set or advance the baseline before the first live sample, but never
        // grant steps. An equal-timestamp cache hit can seed a reset baseline.
        if (sensorType != COUNTER || count >= GOAL || timestamp < 0 || timestamp < lastTimestamp
            || (timestamp == lastTimestamp && baseline >= 0) || !validCounterValue(value)) return false
        baseline = value.toLong()
        lastTimestamp = timestamp
        return true
    }

    private fun validCounterValue(value: Float) =
        value.isFinite() && value >= 0 && value.toDouble() <= Long.MAX_VALUE.toDouble()

    fun observe(value: Float, timestamp: Long): Boolean {
        if (!value.isFinite() || value < 0 || timestamp < 0 || timestamp <= lastTimestamp || count >= GOAL) return false
        if (sensorType == DETECTOR) {
            if (value != 1f || timestamp < acceptingSince) return false
            lastTimestamp = timestamp
            count = (count + 1).coerceAtMost(GOAL)
            return true
        }
        if (sensorType != COUNTER || !validCounterValue(value)) return false
        val raw = value.toLong()
        lastTimestamp = timestamp
        // A new boot, sensor reset or first sample establishes a baseline; it never grants raw lifetime steps.
        if (baseline >= 0 && raw >= baseline) {
            val delta = (raw - baseline).coerceAtMost(GOAL)
            count = (count + delta).coerceAtMost(GOAL)
        }
        baseline = raw
        return true
    }
}
