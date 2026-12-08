package com.capstonedesign2026.platform

import android.app.Activity
import android.app.AlertDialog
import android.os.Looper
import android.widget.TextView
import com.google.android.play.core.appupdate.testing.FakeAppUpdateManager
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import org.robolectric.shadows.ShadowAlertDialog
import org.robolectric.util.ReflectionHelpers
import org.robolectric.util.ReflectionHelpers.ClassParameter
import java.time.Duration

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [33])
class PlayUpdatePromptTest {
    class FocusedActivity : Activity() {
        var focused = true
        override fun hasWindowFocus(): Boolean = focused
    }

    private fun controller() = Robolectric.buildActivity(FocusedActivity::class.java).setup()
    private fun settle() = shadowOf(Looper.getMainLooper()).idleFor(Duration.ofSeconds(1))

    @Test fun noUpdateKeepsAppUninterrupted() {
        val activity = controller().get()
        val manager = FakeAppUpdateManager(activity)
        PlayUpdatePrompt(loadAnnouncement = { it(null) }) { manager }.attach(activity)
        settle()
        assertNull(ShadowAlertDialog.getLatestAlertDialog())
    }

    @Test fun leavingBeforeCheckSuppressesPrompt() {
        val controller = controller()
        val activity = controller.get()
        val manager = FakeAppUpdateManager(activity).apply { setUpdateAvailable(42) }
        PlayUpdatePrompt(loadAnnouncement = { it(null) }) { manager }.attach(activity)
        controller.pause().stop()
        settle()
        assertNull(ShadowAlertDialog.getLatestAlertDialog())
    }

    @Test fun pressingLaterOnlySuppressesPromptUntilNextEntry() {
        val controller = controller()
        val activity = controller.get()
        val manager = FakeAppUpdateManager(activity).apply { setUpdateAvailable(42) }
        val prompt = PlayUpdatePrompt(loadAnnouncement = { it(null) }) { manager }
        prompt.attach(activity)
        settle()
        val first = ShadowAlertDialog.getLatestAlertDialog()
        assertTrue(first.isShowing)
        assertEquals(
            "새 업데이트가 있습니다. 앱을 업데이트해야 최신 테스트 방식 적용이 가능하므로 가급적 빠르게 업데이트해주시면 감사하겠습니다.",
            first.findViewById<TextView>(android.R.id.message).text.toString()
        )
        first.getButton(AlertDialog.BUTTON_NEGATIVE).performClick()
        prompt.attach(activity)
        settle()
        assertFalse(first.isShowing)
        assertSame(first, ShadowAlertDialog.getLatestAlertDialog())

        controller.pause().stop().restart().start().resume().visible()
        settle()
        val next = ShadowAlertDialog.getLatestAlertDialog()
        assertNotSame(first, next)
        assertTrue(next.isShowing)
    }

    @Test fun waitingForAnotherDialogDoesNotSkipUpdatePrompt() {
        val activity = controller().get()
        val manager = FakeAppUpdateManager(activity).apply { setUpdateAvailable(42) }
        activity.focused = false
        PlayUpdatePrompt(loadAnnouncement = { it(null) }) { manager }.attach(activity)
        shadowOf(Looper.getMainLooper()).idleFor(Duration.ofSeconds(20))
        assertNull(ShadowAlertDialog.getLatestAlertDialog())
        activity.focused = true
        ReflectionHelpers.callInstanceMethod<Void>(activity.window.decorView.viewTreeObserver,
            "dispatchOnWindowFocusChange", ClassParameter.from(Boolean::class.javaPrimitiveType, true))
        settle()
        assertTrue(ShadowAlertDialog.getLatestAlertDialog().isShowing)
    }

    @Test fun acknowledgingAnnouncementSuppressesItOnTheNextEntry() {
        val controller = controller()
        val activity = controller.get()
        val manager = FakeAppUpdateManager(activity)
        val item = checkNotNull(PbtAnnouncementFeed.parse("## 테스트 공지\n\n테스트 본문"))
        val prompt = PlayUpdatePrompt(loadAnnouncement = { it(item) }) { manager }
        prompt.attach(activity)
        settle()
        val first = ShadowAlertDialog.getLatestAlertDialog()
        assertEquals("테스트 본문", first.findViewById<TextView>(android.R.id.message).text.toString())
        assertTrue(first.getButton(AlertDialog.BUTTON_NEGATIVE)?.isShown != true)
        first.getButton(AlertDialog.BUTTON_POSITIVE).performClick()
        settle()

        controller.pause().stop().restart().start().resume().visible()
        settle()
        assertSame(first, ShadowAlertDialog.getLatestAlertDialog())
        assertFalse(first.isShowing)
    }

    @Test fun updateOpensThisPackagesPlayListing() {
        val activity = controller().get()
        val manager = FakeAppUpdateManager(activity).apply { setUpdateAvailable(42) }
        PlayUpdatePrompt(loadAnnouncement = { it(null) }) { manager }.attach(activity)
        settle()
        ShadowAlertDialog.getLatestAlertDialog().getButton(AlertDialog.BUTTON_POSITIVE).performClick()
        settle()
        val intent = shadowOf(activity).nextStartedActivity
        assertEquals("com.android.vending", intent.`package`)
        assertEquals(activity.packageName, intent.data?.getQueryParameter("id"))
    }
}
