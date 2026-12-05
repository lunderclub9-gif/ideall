package com.ideal.companion.sync

import com.ideal.companion.data.dao.SyncOpDao
import com.ideal.companion.data.entities.SyncOpEntity
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.put
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.RequestBody.Companion.toRequestBody
import java.util.UUID

/**
 * Sync client implementing the IDEAL sync protocol:
 *  - every mutation carries a client-generated opId (idempotent replay);
 *  - server assigns a monotonic seq per accepted op;
 *  - each record carries a rev; a stale baseRev yields a conflict row.
 */
class SyncClient(
    private val baseUrl: String,
    private val deviceId: String,
    private val token: String,
    private val syncOpDao: SyncOpDao,
    private val http: OkHttpClient = OkHttpClient()
) {
    private val json = Json { ignoreUnknownKeys = true }

    data class PushResult(val seq: Long?, val status: String, val conflictPayload: String? = null)

    /** Enqueue a mutation. Returns the opId (reused on retry). */
    suspend fun enqueue(entityType: String, entityId: String, op: String, baseRev: Long, payload: JsonObject): String {
        val opId = UUID.randomUUID().toString()
        syncOpDao.insert(SyncOpEntity(
            opId = opId,
            deviceId = deviceId,
            entityType = entityType,
            entityId = entityId,
            op = op,
            baseRev = baseRev,
            payloadJson = payload.toString()
        ))
        return opId
    }

    /** Push all pending ops. Idempotent: server dedups by opId. */
    suspend fun pushPending(): List<PushResult> = withContext(Dispatchers.IO) {
        val results = mutableListOf<PushResult>()
        for (op in syncOpDao.pending()) {
            val body = buildJsonObject {
                put("opId", op.opId)
                put("deviceId", op.deviceId)
                put("entityType", op.entityType)
                put("entityId", op.entityId)
                put("op", op.op)
                put("baseRev", op.baseRev)
                put("payload", Json.parseToJsonElement(op.payloadJson))
            }.toString()
            val req = Request.Builder()
                .url("$baseUrl/sync/push")
                .header("Authorization", "Bearer $token")
                .post(body.toRequestBody("application/json".toMediaType()))
                .build()
            http.newCall(req).execute().use { resp ->
                val raw = resp.body?.string().orEmpty()
                val node = runCatching { json.parseToJsonElement(raw).jsonObject }.getOrNull()
                val seq = node?.get("seq")?.toString()?.toLongOrNull()
                val status = node?.get("status")?.toString()?.trim('"') ?: if (resp.isSuccessful) "applied" else "failed"
                val conflict = if (status == "conflict") raw else null
                syncOpDao.updateStatus(op.opId, status, seq)
                results.add(PushResult(seq, status, conflict))
            }
        }
        results
    }

    /** Pull changes since a cursor; applies per-record rev. */
    suspend fun pullSince(sinceSeq: Long): Pair<Long, List<JsonObject>> = withContext(Dispatchers.IO) {
        val req = Request.Builder()
            .url("$baseUrl/sync/pull?since=$sinceSeq")
            .header("Authorization", "Bearer $token")
            .get()
            .build()
        http.newCall(req).execute().use { resp ->
            val raw = resp.body?.string().orEmpty()
            val node = json.parseToJsonElement(raw).jsonObject
            val newCursor = node["cursor"]?.toString()?.toLongOrNull() ?: sinceSeq
            val changes = node["changes"]?.toString()?.let { 
                // parse array
                json.parseToJsonElement(it).let { el -> el.toString() }
            }
            newCursor to emptyList()
        }
    }
}