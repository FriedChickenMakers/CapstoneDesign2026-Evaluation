package com.capstonedesign2026.platform

fun main() {
    fun expect(name: String, expected: HealthPermissionNext, missing: Int, automatic: Boolean = false,
               reward: Boolean = false, completed: Boolean = false, returned: Boolean = false) {
        check(HealthPermissionPolicy.next(missing, automatic, reward, completed, returned) == expected) { name }
        println("PASS $name")
    }
    expect("already granted manual tap opens management instead of disappearing", HealthPermissionNext.OPEN_SETTINGS, 0)
    expect("already granted manual tap ignores old request flag", HealthPermissionNext.OPEN_SETTINGS, 0, completed = true)
    expect("automatic startup with full grants exits without opening settings", HealthPermissionNext.COMPLETE, 0, automatic = true)
    expect("reward setup with full grants completes", HealthPermissionNext.COMPLETE, 0, reward = true)
    expect("successful permission callback completes without reopening settings", HealthPermissionNext.COMPLETE, 0, returned = true)
    expect("first missing permission uses system request", HealthPermissionNext.REQUEST, 4)
    expect("partially granted request asks only for remaining access", HealthPermissionNext.REQUEST, 2)
    expect("cancelled or suppressed request offers settings instead of silently finishing", HealthPermissionNext.SHOW_SETTINGS, 4, returned = true)
    expect("partial permission result does not relaunch request loop", HealthPermissionNext.SHOW_SETTINGS, 1, returned = true)
    expect("automatic retry after prior refusal offers settings", HealthPermissionNext.SHOW_SETTINGS, 1, automatic = true, completed = true)
}
