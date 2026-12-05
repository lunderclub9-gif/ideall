package com.ideal.companion

import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import com.ideal.companion.data.entities.DocumentEntity
import com.ideal.companion.data.entities.SyncOpEntity
import com.ideal.companion.security.PairingCredentials
import com.ideal.companion.security.PairingStore
import com.ideal.companion.sync.MtlsClientFactory
import com.ideal.companion.sync.PairingApiClient
import com.ideal.companion.sync.SyncClient
import com.ideal.companion.sync.SyncCursorStore
import com.ideal.companion.sync.SyncWorker
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.util.UUID

class MainActivity : ComponentActivity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        SyncWorker.schedule(this)
        setContent { MaterialTheme { IdealScreen(application as IdealApp) } }
    }
}

@Composable
fun IdealScreen(app: IdealApp) {
    val db = app.database
    val documents by db.documentDao().observeAll().collectAsState(initial = emptyList())
    val pending by db.syncOpDao().observePendingCount().collectAsState(initial = 0)
    val conflicts by db.syncOpDao().observeConflictCount().collectAsState(initial = 0)
    val scope = rememberCoroutineScope()
    val pairingStore = remember { PairingStore(app) }
    var credentials by remember { mutableStateOf(pairingStore.load()) }
    var showAdd by remember { mutableStateOf(false) }
    var showPair by remember { mutableStateOf(false) }
    var title by remember { mutableStateOf("") }
    var folder by remember { mutableStateOf("") }
    var host by remember { mutableStateOf("") }
    var port by remember { mutableStateOf("8443") }
    var fingerprint by remember { mutableStateOf("") }
    var pairingId by remember { mutableStateOf("") }
    var code by remember { mutableStateOf("") }
    var sas by remember { mutableStateOf("") }
    var feedback by remember { mutableStateOf("Mode hors ligne prêt.") }
    var busy by remember { mutableStateOf(false) }

    Surface(modifier = Modifier.fillMaxSize(), color = MaterialTheme.colorScheme.background) {
        Column(Modifier.fillMaxSize().padding(18.dp)) {
            Text("IDEAL Companion", style = MaterialTheme.typography.headlineMedium)
            Text("Gestion locale • synchronisation sécurisée", style = MaterialTheme.typography.bodyMedium)
            Spacer(Modifier.height(12.dp))
            Card(Modifier.fillMaxWidth()) {
                Column(Modifier.padding(14.dp)) {
                    Text(if (credentials == null) "Appareil non appairé" else "Connecté : " + credentials!!.serverHost)
                    Text("Documents locaux : " + documents.size + " • En attente : " + pending + " • Conflits : " + conflicts)
                    Text(feedback, style = MaterialTheme.typography.bodySmall)
                    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                        Button(onClick = { showPair = true }) { Text(if (credentials == null) "Appairer" else "Changer de serveur") }
                        Button(enabled = credentials != null && !busy, onClick = {
                            scope.launch {
                                busy = true
                                feedback = "Synchronisation en cours…"
                                try {
                                    val cfg = credentials!!
                                    val client = SyncClient(cfg.serverUrl, cfg.deviceId, db.syncOpDao(), db.documentDao(), MtlsClientFactory.create(cfg))
                                    withContext(Dispatchers.IO) { client.pushPending() }
                                    val cursorStore = SyncCursorStore(app)
                                    val next = withContext(Dispatchers.IO) { client.pullSince(cursorStore.get()) }
                                    cursorStore.set(next)
                                    feedback = "Synchronisation terminée. Séquence serveur : " + next
                                } catch (ex: Exception) {
                                    feedback = "Synchronisation impossible : " + (ex.message ?: "erreur réseau")
                                } finally { busy = false }
                            }
                        }) { Text("Synchroniser") }
                    }
                }
            }
            Spacer(Modifier.height(14.dp))
            Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                Text("Documents", style = MaterialTheme.typography.titleLarge)
                Button(onClick = { showAdd = true }) { Text("Ajouter") }
            }
            LazyColumn(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                items(documents, key = { it.id }) { doc ->
                    Card(Modifier.fillMaxWidth()) {
                        Column(Modifier.padding(12.dp)) {
                            Text(doc.title, style = MaterialTheme.typography.titleMedium)
                            Text((doc.folder ?: "Sans dossier") + " • Révision " + doc.rev, style = MaterialTheme.typography.bodySmall)
                        }
                    }
                }
            }
        }
    }

    if (showAdd) {
        AlertDialog(
            onDismissRequest = { showAdd = false },
            title = { Text("Nouveau document") },
            text = {
                Column {
                    OutlinedTextField(title, { title = it }, label = { Text("Titre") })
                    OutlinedTextField(folder, { folder = it }, label = { Text("Dossier (facultatif)") })
                }
            },
            confirmButton = {
                TextButton(onClick = {
                    val clean = title.trim()
                    if (clean.isNotEmpty()) {
                        scope.launch {
                            val id = UUID.randomUUID().toString()
                            val now = System.currentTimeMillis()
                            db.documentDao().upsert(DocumentEntity(id, clean, folder.trim().ifEmpty { null }, updatedAt = now))
                            val payload = org.json.JSONObject()
                                .put("title", clean)
                                .put("folder", folder.trim())
                                .put("docType", org.json.JSONObject.NULL)
                                .toString()
                            db.syncOpDao().insert(SyncOpEntity(
                                opId = UUID.randomUUID().toString(),
                                deviceId = credentials?.deviceId ?: "pending-pairing",
                                entityId = id,
                                op = "create",
                                baseRev = 0,
                                payloadJson = payload
                            ))
                            title = ""; folder = ""; showAdd = false
                            feedback = "Document enregistré localement. Il sera envoyé lors de la prochaine synchronisation."
                        }
                    }
                }) { Text("Enregistrer") }
            },
            dismissButton = { TextButton(onClick = { showAdd = false }) { Text("Annuler") } }
        )
    }

    if (showPair) {
        AlertDialog(
            onDismissRequest = { showPair = false },
            title = { Text("Appairage sécurisé") },
            text = {
                Column {
                    Text("Recopiez les informations affichées dans la fenêtre « Appairer Android » sur votre PC.")
                    OutlinedTextField(host, { host = it }, label = { Text("Hôte du serveur") })
                    OutlinedTextField(port, { port = it }, label = { Text("Port HTTPS") })
                    OutlinedTextField(fingerprint, { fingerprint = it }, label = { Text("Empreinte TLS SHA-256") })
                    OutlinedTextField(pairingId, { pairingId = it }, label = { Text("Identifiant de session") })
                    OutlinedTextField(code, { code = it }, label = { Text("Code d'appairage") })
                    OutlinedTextField(sas, { sas = it }, label = { Text("Code SAS") })
                }
            },
            confirmButton = {
                TextButton(enabled = !busy, onClick = {
                    scope.launch {
                        busy = true
                        feedback = "Vérification du certificat et appairage…"
                        try {
                            val claim = PairingApiClient().claim(host.trim(), port.toInt(), fingerprint, pairingId.trim(), code.trim(), sas.trim(), "IDEAL Companion")
                            require(claim.ok && claim.deviceId.isNotBlank()) { "Le serveur n'a pas confirmé l'appairage." }
                            require(claim.serverFingerprint.equals(fingerprint.replace(":", "").replace(" ", ""), ignoreCase = true)) { "L'empreinte retournée ne correspond pas à celle vérifiée." }
                            val cfg = PairingCredentials(
                                serverUrl = "https://" + claim.serverHost + ":" + claim.serverPort,
                                serverHost = claim.serverHost,
                                serverPort = claim.serverPort,
                                serverId = claim.serverId,
                                serverFingerprint = claim.serverFingerprint,
                                deviceId = claim.deviceId,
                                clientPfx = android.util.Base64.decode(claim.certificatePfxBase64, android.util.Base64.DEFAULT),
                                caCertificate = android.util.Base64.decode(claim.caCertificateBase64, android.util.Base64.DEFAULT)
                            )
                            pairingStore.save(cfg);credentials = cfg;showPair = false
                            feedback = "Appareil appairé. La synchronisation sécurisée est prête."
                        } catch (ex: Exception) {
                            feedback = "Appairage refusé : " + (ex.message ?: "erreur")
                        } finally { busy = false }
                    }
                }) { Text("Vérifier et appairer") }
            },
            dismissButton = { TextButton(onClick = { showPair = false }) { Text("Fermer") } }
        )
    }
}
