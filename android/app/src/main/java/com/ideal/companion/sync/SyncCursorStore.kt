package com.ideal.companion.sync

import android.content.Context

class SyncCursorStore(context: Context) {
    private val prefs = context.getSharedPreferences("ideal_sync_state", Context.MODE_PRIVATE)
    fun get(): Long = prefs.getLong("server_seq", 0L)
    fun set(value: Long) { prefs.edit().putLong("server_seq", value).apply() }
}
