package com.ideal.companion.data.dao

import androidx.room.Dao
import androidx.room.Insert
import androidx.room.OnConflictStrategy
import androidx.room.Query
import com.ideal.companion.data.entities.SyncOpEntity
import kotlinx.coroutines.flow.Flow

@Dao
interface SyncOpDao {
    @Query("SELECT * FROM sync_op WHERE status = 'pending' ORDER BY createdAt")
    suspend fun pending(): List<SyncOpEntity>

    @Query("SELECT * FROM sync_op ORDER BY createdAt DESC")
    fun observeAll(): Flow<List<SyncOpEntity>>

    @Insert(onConflict = OnConflictStrategy.REPLACE)
    suspend fun insert(operation: SyncOpEntity)

    @Query("UPDATE sync_op SET status = :status, serverSeq = :seq WHERE opId = :opId")
    suspend fun updateStatus(opId: String, status: String, seq: Long?)

    @Query("SELECT COUNT(*) FROM sync_op WHERE status = 'pending'")
    fun observePendingCount(): Flow<Int>

    @Query("SELECT COUNT(*) FROM sync_op WHERE status = 'conflict'")
    fun observeConflictCount(): Flow<Int>

    @Query("SELECT EXISTS(SELECT 1 FROM sync_op WHERE entityId = :entityId AND status IN ('pending','conflict'))")
    suspend fun hasLocalUnresolvedOperation(entityId: String): Boolean
}
