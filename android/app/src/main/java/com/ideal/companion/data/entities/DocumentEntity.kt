package com.ideal.companion.data.entities

import androidx.room.Entity
import androidx.room.PrimaryKey

@Entity(tableName = "documents")
data class DocumentEntity(
    @PrimaryKey val id: String,
    val title: String,
    val folder: String? = null,
    val docType: String? = null,
    val rev: Long = 1,
    val seq: Long = 0,
    val updatedAt: Long = System.currentTimeMillis(),
    val deletedAt: Long? = null
)
