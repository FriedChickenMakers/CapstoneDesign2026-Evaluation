package com.capstonedesign2026.platform

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Intent
import android.content.pm.ServiceInfo
import android.hardware.Sensor
import android.hardware.SensorEvent
import android.hardware.SensorEventListener
import android.hardware.SensorManager
import android.os.Build
import android.os.Handler
import android.os.IBinder
import android.os.Looper

/** Session-scoped step tracking; deliberately shares the bridge process and never awards rewards. */
class PracticeWalkService : Service(), SensorEventListener {
    companion object { const val NOTIFICATION_ID=2604; private const val CHANNEL="capstone_practice_walk" }
    private var token=""
    private var manager: SensorManager?=null
    private var registeredType=0
    private var latestStartId=0
    override fun onCreate() {
        super.onCreate()
    }
    private fun promote() {
        getSystemService(NotificationManager::class.java).createNotificationChannel(
            NotificationChannel(CHANNEL,"걷기 실습",NotificationManager.IMPORTANCE_LOW).apply { setShowBadge(false) })
        val open=packageManager.getLaunchIntentForPackage(packageName)?.let {
            PendingIntent.getActivity(this,0,it,PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE) }
        val notification=Notification.Builder(this,CHANNEL).setSmallIcon(android.R.drawable.ic_menu_compass)
            .setContentTitle("걷기 실습 중").setContentText("휴대폰으로 30걸음을 확인하고 있어요.")
            .setContentIntent(open).setOnlyAlertOnce(true).setOngoing(true).setCategory(Notification.CATEGORY_SERVICE).build()
        if(Build.VERSION.SDK_INT>=Build.VERSION_CODES.UPSIDE_DOWN_CAKE)
            startForeground(NOTIFICATION_ID,notification,ServiceInfo.FOREGROUND_SERVICE_TYPE_HEALTH)
        else startForeground(NOTIFICATION_ID,notification)
    }
    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        val requested=intent?.getStringExtra("token") ?: ""
        if(PracticeWalkRepository.current(requested)==null) { if(token.isEmpty())stopSelf(startId); return START_NOT_STICKY }
        if(token==requested && registeredType!=0)return START_NOT_STICKY
        manager?.unregisterListener(this); registeredType=0; token=requested; latestStartId=startId
        try {
            val denied=PracticeWalkRepository.permissionStatus(this)
            if(denied!=null) { PracticeWalkRepository.fail(token,denied,"휴대폰 신체 활동 권한이 필요해요."); stopSelf(startId); return START_NOT_STICKY }
            promote()
            manager=getSystemService(SENSOR_SERVICE) as SensorManager
            for(type in listOf(Sensor.TYPE_STEP_DETECTOR,Sensor.TYPE_STEP_COUNTER)) {
                val sensor=manager!!.getDefaultSensor(type) ?: continue
                if(manager!!.registerListener(this,sensor,SensorManager.SENSOR_DELAY_NORMAL,0,Handler(Looper.getMainLooper()))) {
                    registeredType=type
                    if(!PracticeWalkRepository.registered(this,token,if(type==Sensor.TYPE_STEP_DETECTOR)PracticeWalkCounter.DETECTOR else PracticeWalkCounter.COUNTER)) stopSelf(startId)
                    return START_NOT_STICKY
                }
            }
            PracticeWalkRepository.fail(token,PlatformStatus.UNSUPPORTED,"휴대폰 걸음 센서를 사용할 수 없어요.")
        } catch (_:Exception) {
            val denied=PracticeWalkRepository.permissionStatus(this)
            PracticeWalkRepository.fail(token,denied ?: PlatformStatus.SERVICE_UNAVAILABLE,
                if(denied!=null)"휴대폰 신체 활동 권한이 필요해요." else "걸음 센서 연결을 확인해 주세요.")
        }
        stopSelf(startId); return START_NOT_STICKY
    }
    override fun onSensorChanged(event: SensorEvent?) {
        if(event==null || event.sensor.type!=registeredType || event.values.isEmpty())return
        if(!PracticeWalkRepository.event(this,token,event.values[0],event.timestamp) && !PracticeWalkRepository.hasActive())stopSelf(latestStartId)
    }
    override fun onAccuracyChanged(sensor: Sensor?, accuracy: Int)=Unit
    override fun onDestroy() { manager?.unregisterListener(this); PracticeWalkRepository.destroyed(token); stopForeground(STOP_FOREGROUND_REMOVE); super.onDestroy() }
    override fun onBind(intent: Intent?): IBinder?=null
}
