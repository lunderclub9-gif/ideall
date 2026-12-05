package com.ideal.companion.data

import androidx.room.Database
import androidx.room.RoomDatabase
import com.ideal.companion.data.dao.DocumentDao
import com.ideal.companion.data.dao.SyncOpDao
import com.ideal.companion.data.entities.DocumentEntity
import com.ideal.companion.data.entities.SyncOpEntity

@Database(
    entities = [DocumentEntity::class, SyncOpEntity::class],
    version = 1,
    exportSchema = true
)
abstract class IdealDatabase : RoomDatabase() {
    abstract fun documentDao(): DocumentDao
    abstract fun syncOpDao(): SyncOpDao
}
