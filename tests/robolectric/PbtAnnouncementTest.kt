package com.capstonedesign2026.platform

import android.app.Activity
import android.app.AlertDialog
import android.widget.TextView
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config
import java.text.Normalizer

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [33])
class PbtAnnouncementTest {
    @Test fun firstUsableTitleSectionWinsAndBodyIsPlainText() {
        val markdown = "\uFEFF# 공개 테스트 공지\r\n" +
            "## 본문 없음\r\n\r\n" +
            "## 진행 안내\r\n" +
            "**기록 안내**\r\n\r\n- 설정에서 확인해 주세요.\r\n\r\n" +
            "## 다음 안내\r\n아래에 배치된 공지입니다."
        val notice = requireNotNull(PbtAnnouncementFeed.parse(markdown))
        assertEquals("진행 안내", notice.title)
        assertEquals("**기록 안내**\n\n- 설정에서 확인해 주세요.", notice.body)
        assertTrue(notice.id.matches(Regex("[0-9a-f]{64}")))
    }

    @Test fun fencedHeadingsAreExcludedAndOversizedSectionsAreSkipped() {
        val markdown = """
            ~~~
            ## 위장 제목
            공지로 선택하지 않아요.
            ~~~
            ## 진행 안내
            예시:
            ~~~
            ## 예시 제목
            ~~~
            ## 이후 안내
            이 공지는 선택하지 않아요.
        """.trimIndent()
        val notice = requireNotNull(PbtAnnouncementFeed.parse(markdown))
        assertEquals("진행 안내", notice.title)
        assertEquals("예시:\n~~~\n## 예시 제목\n~~~", notice.body)
        assertEquals("짧은 공지", PbtAnnouncementFeed.parse(
            "## 너무 긴 본문\n" + "가".repeat(4001) + "\n## 짧은 공지\n공지"
        )?.title)
        assertNull(PbtAnnouncementFeed.parse("## 제목만 있음\n\t\n"))
        assertNull(PbtAnnouncementFeed.parse("a".repeat(65537)))
    }

    @Test fun normalizedNoticeIdIsIndependentOfMetadataAndArchiveOrderButChangesOnEdit() {
        val original = requireNotNull(PbtAnnouncementFeed.parse(
            "# 공지\n## 진행 안내\n먼저 확인해 주세요.\n## 이전 안내 A\nA\n## 이전 안내 B\nB"
        ))
        val caption = Normalizer.normalize("진행 안내", Normalizer.Form.NFD)
        val moved = requireNotNull(PbtAnnouncementFeed.parse(
            "\uFEFF# 바뀐 메타데이터\r\n<!-- 편집 설명 -->\r\n\r\n##  ${caption}  \r\n\r\n" +
            "먼저 확인해 주세요.   \r\n\r\n## 이전 안내 B\r\nB\r\n## 이전 안내 A\r\nA"
        ))
        assertEquals(original, moved)
        val edited = requireNotNull(PbtAnnouncementFeed.parse("## 진행 안내\n나중에 확인해 주세요."))
        assertNotEquals(original.id, edited.id)
    }

    @Test fun confirmationPersistsByContentAcrossActivitiesAndCancellationDoesNot() {
        val controller = Robolectric.buildActivity(Activity::class.java).setup()
        val activity = controller.get()
        val notice = requireNotNull(PbtAnnouncementFeed.parse("## 진행 안내\n설정에서 확인해 주세요."))
        val dismissed = PbtAnnouncementPrompt.show(activity, notice)
        assertTrue(dismissed.isShowing)
        assertEquals(notice.body, dismissed.findViewById<TextView>(android.R.id.message).text.toString())
        dismissed.cancel()
        assertFalse(PbtAnnouncementPrompt.isAcknowledged(activity, notice))

        val accepted = PbtAnnouncementPrompt.show(activity, notice)
        accepted.getButton(AlertDialog.BUTTON_POSITIVE).performClick()
        assertFalse(accepted.isShowing)
        controller.pause().stop().destroy()

        val reopened = Robolectric.buildActivity(Activity::class.java).setup().get()
        val same = requireNotNull(PbtAnnouncementFeed.parse("# 공지\r\n## 진행 안내\r\n설정에서 확인해 주세요. "))
        val edited = requireNotNull(PbtAnnouncementFeed.parse("## 진행 안내\n미션에서 확인해 주세요."))
        assertTrue(PbtAnnouncementPrompt.isAcknowledged(reopened, same))
        assertFalse(PbtAnnouncementPrompt.isAcknowledged(reopened, edited))
    }
}
