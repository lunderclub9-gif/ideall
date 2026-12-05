package com.ideal.companion.data.entities

import androidx.room.Entity
import androidx.room.PrimaryKey

@Entity(tableName = "sync_op")
data class SyncOpEntity(
    @PrimaryKey val opId: String,
    val deviceId: String,
    val entityType: String = "document",
    val entityId: String,
    val op: String,
    val baseRev: Long = 0,
    val payloadJson: String,
    val status: String = "pending",
    val serverSeq: Long? = null,
    val createdAt: Long = System.currentTimeMillis()
)
