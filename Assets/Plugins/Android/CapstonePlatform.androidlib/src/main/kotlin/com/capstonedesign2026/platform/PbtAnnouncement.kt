package com.capstonedesign2026.platform

import android.app.Activity
import android.app.AlertDialog
import android.content.Context
import android.os.Handler
import android.os.Looper
import java.io.ByteArrayOutputStream
import java.net.HttpURLConnection
import java.net.URL
import java.nio.ByteBuffer
import java.security.MessageDigest
import java.text.Normalizer
import java.util.concurrent.ArrayBlockingQueue
import java.util.concurrent.RejectedExecutionException
import java.util.concurrent.ThreadPoolExecutor
import java.util.concurrent.TimeUnit
import javax.net.ssl.HttpsURLConnection

internal data class PbtAnnouncement(val id: String, val title: String, val body: String)

internal object PbtAnnouncementFeed {
    private const val FEED_URL =
        "https://raw.githubusercontent.com/FriedChickenMakers/CapstoneDesign2026-PBT/main/announcements.md"
    private const val MAX_FEED_BYTES = 64 * 1024
    private const val MAX_TITLE_CHARS = 160
    private const val MAX_BODY_CHARS = 4000
    private const val CONNECT_TIMEOUT_MS = 2500
    private const val READ_TIMEOUT_MS = 2500
    private val deadlineNanos = TimeUnit.SECONDS.toNanos(5)
    private val heading = Regex("""^##[ \t]+(.+)$""")
    private val section = Regex("""^#{1,2}(?:[ \t]|$).*""")
    private val worker = ThreadPoolExecutor(
        1, 1, 30, TimeUnit.SECONDS, ArrayBlockingQueue(1),
        { runnable -> Thread(runnable, "capstone-announcements").apply { isDaemon = true } }
    ).apply { allowCoreThreadTimeOut(true) }

    fun loadLatest(onResult: (PbtAnnouncement?) -> Unit) {
        val main = Handler(Looper.getMainLooper())
        try {
            worker.execute {
                val latest = try { fetch() } catch (_: Exception) { null }
                main.post { onResult(latest) }
            }
        } catch (_: RejectedExecutionException) {
            // A short burst of Activity recreation must not queue network work indefinitely.
            main.post { onResult(null) }
        }
    }

    private fun fetch(): PbtAnnouncement? {
        val deadline = System.nanoTime() + deadlineNanos
        val connection = URL(FEED_URL).openConnection() as HttpsURLConnection
        try {
            connection.requestMethod = "GET"
            connection.instanceFollowRedirects = false
            connection.connectTimeout = CONNECT_TIMEOUT_MS
            connection.readTimeout = READ_TIMEOUT_MS
            connection.useCaches = false
            connection.setRequestProperty("Accept", "text/plain")
            connection.setRequestProperty("Accept-Encoding", "identity")
            if (connection.responseCode != HttpURLConnection.HTTP_OK ||
                connection.contentLengthLong > MAX_FEED_BYTES) return null
            val output = ByteArrayOutputStream()
            connection.inputStream.use { input ->
                val buffer = ByteArray(8192)
                while (true) {
                    if (System.nanoTime() - deadline >= 0) return null
                    val read = input.read(buffer)
                    if (read < 0) break
                    if (output.size() + read > MAX_FEED_BYTES) return null
                    output.write(buffer, 0, read)
                }
            }
            val markdown = Charsets.UTF_8.newDecoder().decode(ByteBuffer.wrap(output.toByteArray())).toString()
            return parse(markdown)
        } finally {
            connection.disconnect()
        }
    }

    fun parse(markdown: String): PbtAnnouncement? {
        if (markdown.length > MAX_FEED_BYTES) return null
        var title: String? = null
        val body = StringBuilder()
        var fence = ""

        fun finishSection(): PbtAnnouncement? {
            val displayedTitle = title ?: return null
            val displayedBody = Normalizer.normalize(body.toString().trim(), Normalizer.Form.NFC)
            if (displayedBody.isEmpty() || displayedBody.length > MAX_BODY_CHARS) return null

            // The title is one line, so a newline separates the two fields
            // unambiguously. Edits outside the displayed notice do not affect its ID.
            val content = "$displayedTitle\n$displayedBody".toByteArray(Charsets.UTF_8)
            val id = MessageDigest.getInstance("SHA-256").digest(content).joinToString("") {
                (it.toInt() and 0xff).toString(16).padStart(2, '0')
            }
            return PbtAnnouncement(id, displayedTitle, displayedBody)
        }

        for (line in markdown.removePrefix("\uFEFF").lineSequence()) {
            val trimmed = line.trimStart()
            val fenceChar = trimmed.firstOrNull()
            val fenceRun = if (fenceChar == '`' || fenceChar == '~')
                trimmed.takeWhile { it == fenceChar } else ""
            if (fence.isNotEmpty()) {
                if (fenceRun.startsWith(fence) && trimmed.drop(fenceRun.length).isBlank()) fence = ""
            } else if (fenceRun.length >= 3) {
                fence = fenceRun
            } else if (section.matches(line)) {
                // New notices go on top. Skip unusable sections and stop
                // as soon as we find the first complete notice.
                finishSection()?.let { return it }
                title = heading.matchEntire(line)?.groupValues?.get(1)?.trim()
                    ?.let { Normalizer.normalize(it, Normalizer.Form.NFC) }
                    ?.takeIf { it.isNotEmpty() && it.length <= MAX_TITLE_CHARS }
                body.clear()
                continue
            }
            if (title != null) body.append(line.trimEnd()).append('\n')
        }
        return finishSection()
    }
}

internal object PbtAnnouncementPrompt {
    private const val ACKNOWLEDGEMENTS = "capstone_pbt_announcements"

    fun isAcknowledged(context: Context, notice: PbtAnnouncement): Boolean =
        context.getSharedPreferences(ACKNOWLEDGEMENTS, Context.MODE_PRIVATE).getBoolean(notice.id, false)

    fun show(activity: Activity, notice: PbtAnnouncement): AlertDialog {
        val dialog = AlertDialog.Builder(activity)
            .setTitle(notice.title)
            .setMessage(notice.body)
            .setPositiveButton("확인", null)
            .show()
        dialog.getButton(AlertDialog.BUTTON_POSITIVE).setOnClickListener {
            // Back or a window dismiss never reaches this handler.
            val preferences = activity.getSharedPreferences(ACKNOWLEDGEMENTS, Context.MODE_PRIVATE)
            if (preferences.edit().putBoolean(notice.id, true).commit()) {
                dialog.dismiss()
            } else {
                // A failed commit can still update the in-memory map.
                preferences.edit().remove(notice.id).apply()
            }
        }
        return dialog
    }
}
