package com.capstonedesign2026.platform

import android.app.Activity
import android.app.AlertDialog
import android.app.Application
import android.content.ActivityNotFoundException
import android.content.Context
import android.content.Intent
import android.net.Uri
import android.os.Bundle
import android.view.ViewTreeObserver
import com.google.android.play.core.appupdate.AppUpdateManager
import com.google.android.play.core.appupdate.AppUpdateManagerFactory
import com.google.android.play.core.install.model.UpdateAvailability
import java.lang.ref.WeakReference

/** Play determines availability for the account, package and track on this device. */
internal class PlayUpdatePrompt(
    private val loadAnnouncement: ((PbtAnnouncement?) -> Unit) -> Unit = PbtAnnouncementFeed::loadLatest,
    private val createManager: (Context) -> AppUpdateManager = AppUpdateManagerFactory::create
) : Application.ActivityLifecycleCallbacks {
    private var trackedActivity = WeakReference<Activity>(null)
    private var dialog = WeakReference<AlertDialog>(null)
    private var foreground = false
    private var entry = 0L
    private var ready = false
    private var checked = false
    private var updateAvailable = false
    private var pendingAnnouncement: PbtAnnouncement? = null
    private var openingPlayListing = false
    private val onWindowFocus = ViewTreeObserver.OnWindowFocusChangeListener { focused ->
        if (focused) trackedActivity.get()?.let(::dispatchWhenReady)
    }

    fun attach(activity: Activity) {
        activity.runOnUiThread {
            val previous = trackedActivity.get()
            if (previous === activity || activity.isFinishing || activity.isDestroyed) return@runOnUiThread
            previous?.let(::unregister)
            trackedActivity = WeakReference(activity)
            dialog.clear()
            foreground = false
            activity.registerActivityLifecycleCallbacks(this)
            activity.window.decorView.viewTreeObserver.addOnWindowFocusChangeListener(onWindowFocus)
            // Unity may finish loading after the Activity's initial onStart.
            onActivityStarted(activity)
        }
    }

    override fun onActivityStarted(activity: Activity) {
        if (trackedActivity.get() !== activity) return
        foreground = true
        ready = false
        checked = dialog.get()?.isShowing == true
        updateAvailable = false
        pendingAnnouncement = null
        openingPlayListing = false
        val currentEntry = ++entry
        activity.window.decorView.postDelayed({
            if (currentEntry == entry) {
                ready = true
                dispatchWhenReady(activity)
            }
        }, 750)
    }

    override fun onActivityStopped(activity: Activity) {
        if (trackedActivity.get() === activity) foreground = false
    }

    override fun onActivityDestroyed(activity: Activity) {
        if (trackedActivity.get() !== activity) return
        unregister(activity)
        foreground = false
        trackedActivity.clear()
        dialog.clear()
    }

    private fun unregister(activity: Activity) {
        activity.unregisterActivityLifecycleCallbacks(this)
        activity.window.decorView.viewTreeObserver.removeOnWindowFocusChangeListener(onWindowFocus)
    }

    override fun onActivityCreated(activity: Activity, state: Bundle?) = Unit
    override fun onActivityResumed(activity: Activity) = Unit
    override fun onActivityPaused(activity: Activity) = Unit
    override fun onActivitySaveInstanceState(activity: Activity, state: Bundle) = Unit

    private fun dispatchWhenReady(activity: Activity) {
        if (!foreground || !ready || trackedActivity.get() !== activity ||
            activity.isFinishing || activity.isDestroyed || !activity.hasWindowFocus() ||
            openingPlayListing || dialog.get()?.isShowing == true) return
        if (!checked) {
            checked = true
            check(activity, entry)
            checkAnnouncement(activity, entry)
            return
        }
        if (updateAvailable) {
            updateAvailable = false
            show(activity)
            return
        }
        val announcement = pendingAnnouncement ?: return
        pendingAnnouncement = null
        try {
            if (!PbtAnnouncementPrompt.isAcknowledged(activity, announcement)) {
                dialog = WeakReference(PbtAnnouncementPrompt.show(activity, announcement))
            }
        } catch (_: RuntimeException) { /* An unavailable window must not interrupt startup. */ }
    }

    private fun checkAnnouncement(activity: Activity, currentEntry: Long) {
        val checkedActivity = WeakReference(activity)
        loadAnnouncement { announcement ->
            val target = checkedActivity.get() ?: return@loadAnnouncement
            if (announcement == null || !foreground || currentEntry != entry ||
                trackedActivity.get() !== target) return@loadAnnouncement
            pendingAnnouncement = announcement
            dispatchWhenReady(target)
        }
    }

    private fun check(activity: Activity, currentEntry: Long) {
        try {
            @Suppress("DEPRECATION")
            val installedVersion = activity.packageManager.getPackageInfo(activity.packageName, 0).longVersionCode
            val checkedActivity = WeakReference(activity)
            createManager(activity.applicationContext).appUpdateInfo.addOnSuccessListener { info ->
                val target = checkedActivity.get() ?: return@addOnSuccessListener
                if (info.updateAvailability() == UpdateAvailability.UPDATE_AVAILABLE &&
                    info.availableVersionCode().toLong() > installedVersion) {
                    if (!foreground || currentEntry != entry || trackedActivity.get() !== target) return@addOnSuccessListener
                    updateAvailable = true
                    dispatchWhenReady(target)
                }
            }
        } catch (_: Exception) {
            // Offline or unsupported installs can continue normally.
        }
    }

    private fun show(activity: Activity) {
        try {
            val prompt = AlertDialog.Builder(activity)
                .setMessage("새 업데이트가 있습니다. 앱을 업데이트해야 최신 테스트 방식 적용이 가능하므로 가급적 빠르게 업데이트해주시면 감사하겠습니다.")
                .setNegativeButton("나중에", null)
                .setPositiveButton("업데이트") { _, _ ->
                    openingPlayListing = true
                    openPlayListing(activity)
                }
                .show()
            dialog = WeakReference(prompt)
        } catch (_: RuntimeException) {
            // The window may have closed between the Play result and showing the prompt.
        }
    }

    private fun openPlayListing(activity: Activity) {
        val packageId = Uri.encode(activity.packageName)
        try {
            activity.startActivity(Intent(Intent.ACTION_VIEW, Uri.parse("market://details?id=$packageId"))
                .setPackage("com.android.vending"))
        } catch (_: ActivityNotFoundException) {
            try {
                activity.startActivity(Intent(Intent.ACTION_VIEW,
                    Uri.parse("https://play.google.com/store/apps/details?id=$packageId")))
            } catch (_: RuntimeException) { /* The browser may also be unavailable. */ }
        } catch (_: SecurityException) { /* The device can restrict store access. */ }
    }
}
