package com.ideal.companion.sync

import android.content.Context
import androidx.work.CoroutineWorker
import androidx.work.ExistingPeriodicWorkPolicy
import androidx.work.PeriodicWorkRequestBuilder
import androidx.work.WorkManager
import androidx.work.NetworkType
import androidx.work.Constraints
import androidx.work.WorkerParameters
import com.ideal.companion.IdealApp
import com.ideal.companion.security.PairingStore
import java.util.concurrent.TimeUnit

class SyncWorker(context: Context, params: WorkerParameters) : CoroutineWorker(context, params) {
    override suspend fun doWork(): Result {
        val credentials = PairingStore(applicationContext).load() ?: return Result.success()
        return try {
            val db = (applicationContext as IdealApp).database
            val client = SyncClient(credentials.serverUrl, credentials.deviceId, db.syncOpDao(), db.documentDao(), MtlsClientFactory.create(credentials))
            client.pushPending()
            val cursorStore = SyncCursorStore(applicationContext)
            cursorStore.set(client.pullSince(cursorStore.get()))
            Result.success()
        } catch (_: Exception) { Result.retry() }
    }

    companion object {
        fun schedule(context: Context) {
            val constraints = Constraints.Builder().setRequiredNetworkType(NetworkType.CONNECTED).build()
            val request = PeriodicWorkRequestBuilder<SyncWorker>(15, TimeUnit.MINUTES).setConstraints(constraints).build()
            WorkManager.getInstance(context).enqueueUniquePeriodicWork("ideal-companion-sync", ExistingPeriodicWorkPolicy.KEEP, request)
        }
    }
}
