package com.ideal.companion.sync

import com.ideal.companion.data.dao.DocumentDao
import com.ideal.companion.data.dao.SyncOpDao
import com.ideal.companion.data.entities.DocumentEntity
import com.ideal.companion.data.entities.SyncOpEntity
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import kotlinx.serialization.Serializable
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import kotlinx.serialization.json.put
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.RequestBody.Companion.toRequestBody
import java.util.UUID

@Serializable
data class PushOp(
    val opId: String,
    val entityType: String = "document",
    val entityId: String,
    val op: String,
    val baseRev: Int = 0,
    val deviceId: String,
    val title: String? = null,
    val folder: String? = null,
    val docType: String? = null
)

@Serializable
data class PushResultItem(
    val opId: String = "",
    val status: String = "",
    val seq: Long = 0,
    val rev: Int = 0,
    val conflictId: String? = null,
    val code: String? = null,
    val message: String? = null
)

@Serializable
data class PushResultDto(
    val results: List<PushResultItem> = emptyList(),
    val serverSeq: Long = 0
)

@Serializable
data class ChangeDto(
    val seq: Long = 0,
    val entityType: String = "document",
    val entityId: String = "",
    val op: String = "",
    val rev: Int = 0,
    val deviceId: String = "",
    val document: DocumentDto? = null
)

@Serializable
data class DocumentDto(
    val id: String = "",
    val title: String = "",
    val folder: String? = null,
    val docType: String? = null,
    val rev: Int = 1,
    val seq: Long = 0,
    val updatedAtUtc: Long = 0,
    val deletedAtUtc: Long? = null
)

@Serializable
data class PullResultDto(
    val nextSeq: Long = 0,
    val hasMore: Boolean = false,
    val changes: List<ChangeDto> = emptyList()
)

class SyncClient(
    private val baseUrl: String,
    private val deviceId: String,
    private val syncOpDao: SyncOpDao,
    private val documentDao: DocumentDao,
    private val http: OkHttpClient = OkHttpClient()
) {
    private val json = Json { ignoreUnknownKeys = true }

    /** Enqueue a mutation; returns opId. */
    suspend fun enqueue(entityType: String, entityId: String, op: String, baseRev: Int, title: String? = null, folder: String? = null, docType: String? = null): String {
        val opId = UUID.randomUUID().toString()
        syncOpDao.insert(SyncOpEntity(
            opId = opId,
            deviceId = deviceId,
            entityType = entityType,
            entityId = entityId,
            op = op,
            baseRev = baseRev.toLong(),
            payloadJson = buildJsonObject {
                put("title", title); put("folder", folder); put("docType", docType)
            }.toString()
        ))
        return opId
    }

    /** Push pending ops; idempotent via opId. */
    suspend fun pushPending(): PushResultDto = withContext(Dispatchers.IO) {
        val ops = syncOpDao.pending().map { o ->
            val p = json.parseToJsonElement(o.payloadJson).jsonObject
            PushOp(
                opId = o.opId,
                entityType = o.entityType,
                entityId = o.entityId,
                op = o.op,
                baseRev = o.baseRev.toInt(),
                deviceId = o.deviceId,
                title = p["title"]?.jsonPrimitive?.content,
                folder = p["folder"]?.jsonPrimitive?.content,
                docType = p["docType"]?.jsonPrimitive?.content
            )
        }
        if (ops.isEmpty()) return@withContext PushResultDto()
        val body = json.encodeToString(kotlinx.serialization.builtins.ListSerializer(PushOp.serializer()), ops)
            .let { """{"operations":$it}""" }
        val req = Request.Builder()
            .url("$baseUrl/v1/sync/push")
            .post(body.toRequestBody("application/json".toMediaType()))
            .build()
        http.newCall(req).execute().use { resp ->
            val raw = resp.body?.string().orEmpty()
            if (!resp.isSuccessful) throw IllegalStateException("Sync push failed (" + resp.code + ").")
            val parsed = json.decodeFromString(PushResultDto.serializer(), raw)
            for (r in parsed.results) {
                syncOpDao.updateStatus(r.opId, r.status, r.seq.takeIf { it > 0 })
            }
            parsed
        }
    }

    /** Pulls every available page, applying changes locally without overwriting pending local operations. */
    suspend fun pullSince(sinceSeq: Long): Long = withContext(Dispatchers.IO) {
        var cursor = sinceSeq
        var keepGoing = true
        while (keepGoing) {
            val req = Request.Builder()
                .url("$baseUrl/v1/sync/changes?since=$cursor&limit=500")
                .get()
                .build()
            http.newCall(req).execute().use { resp ->
                val raw = resp.body?.string().orEmpty()
                if (!resp.isSuccessful) throw IllegalStateException("Sync pull failed (" + resp.code + ").")
                val parsed = json.decodeFromString(PullResultDto.serializer(), raw)
                for (change in parsed.changes) {
                    if (change.entityType == "document" && !syncOpDao.hasLocalUnresolvedOperation(change.entityId)) {
                        if (change.op == "delete") {
                            documentDao.delete(change.entityId)
                        } else if (change.document != null) {
                            val d = change.document
                            documentDao.upsert(DocumentEntity(
                                id = d.id,
                                title = d.title,
                                folder = d.folder,
                                docType = d.docType,
                                rev = d.rev.toLong(),
                                seq = change.seq,
                                deletedAt = d.deletedAtUtc,
                                updatedAt = d.updatedAtUtc
                            ))
                        }
                    }
                }
                keepGoing = parsed.hasMore && parsed.nextSeq > cursor
                cursor = parsed.nextSeq
            }
        }
        cursor
    }
}
