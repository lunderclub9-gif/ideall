using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ideal.Contracts;
using Ideal.Data;
using Microsoft.Extensions.Logging;

namespace Ideal.Server;

/// <summary>
/// The desktop/tray channel (spec v2 §2.4): named pipe, length-prefixed JSON, and an
/// install-time token that any other local process does not have. On Windows the pipe
/// additionally carries an ACL; on Linux (CI) the token is the only control, which is
/// why it is compared in constant time and never logged.
///
/// In first-run mode (<paramref name="setup"/> is set) the only accepted methods are
/// <c>setup.*</c> and <c>status</c>. Documents, backups and sync stay unreachable until the
/// owner has finished provisioning — an unconfigured install is not a working install.
/// </summary>
public sealed class IpcServer(
    ServerState state,
    DocumentService? documents,
    Func<byte[]> getToken,
    Func<string, Task<object?>> backupCommand,
    ILogger<IpcServer> log,
    SetupService? setup = null,
    PairingService? pairing = null,
    ClientService? clients = null,
    SupplierService? suppliers = null,
    EmployeeService? employees = null,
    ConstructionSiteService? sites = null,
    ProjectService? projects = null,
    EntityAttachmentService? entityAttachments = null,
    ContractService? contracts = null,
    InvoiceFinancialService? finance = null,
    FleetAssetService? fleet = null,
    CalendarService? calendar = null,
    TaskService? tasks = null)
{
    private readonly byte[] _token = getToken();
    private readonly PairingService? _pairing = pairing;

    public async Task RunAsync(CancellationToken ct)
    {
        log.LogInformation("IPC endpoint ready on pipe {Pipe}", Protocol.PipeName);

        while (!ct.IsCancellationRequested)
        {
            try
            {
                var pipe = new System.IO.Pipes.NamedPipeServerStream(
                    Protocol.PipeName,
                    System.IO.Pipes.PipeDirection.InOut,
                    10,
                    System.IO.Pipes.PipeTransmissionMode.Byte,
                    System.IO.Pipes.PipeOptions.Asynchronous);

                await pipe.WaitForConnectionAsync(ct).ConfigureAwait(false);
                _ = HandleAsync(pipe, ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                log.LogWarning(ex, "IPC accept loop error");
                await Task.Delay(250, ct).ConfigureAwait(false);
            }
        }
    }

    private async Task HandleAsync(System.IO.Pipes.NamedPipeServerStream pipe, CancellationToken ct)
    {
        await using (pipe)
        {
            try
            {
                // Step 1: authenticate before answering anything.
                var hello = await IpcFraming.ReadAsync(pipe, ct).ConfigureAwait(false);
                if (hello is null) return;

                var envelope = JsonSerializer.Deserialize<IpcEnvelope>(hello, IpcFraming.JsonOptions);
                var presented = envelope?.Args?["token"]?.GetValue<string>() ?? "";
                var helloSid = envelope?.Args?["ownerSid"]?.GetValue<string>();
                if (helloSid is not null) setup?.CaptureOwnerSid(helloSid);
                if (!Authenticate(presented))
                {
                    await ReplyAsync(pipe, new IpcReply
                    {
                        Id = envelope?.Id ?? "",
                        Ok = false,
                        Code = ErrorCodes.Unauthorized,
                        Error = "Jeton local invalide."
                    }, ct).ConfigureAwait(false);
                    return;
                }

                await ReplyAsync(pipe, new IpcReply
                {
                    Id = envelope!.Id,
                    Ok = true,
                    Result = JsonNode.Parse("{\"authenticated\":true}")
                }, ct).ConfigureAwait(false);

                // Step 2: serve requests until the client disconnects.
                while (!ct.IsCancellationRequested)
                {
                    var raw = await IpcFraming.ReadAsync(pipe, ct).ConfigureAwait(false);
                    if (raw is null) return;

                    var request = JsonSerializer.Deserialize<IpcEnvelope>(raw, IpcFraming.JsonOptions);
                    var reqSid = request?.Args?["ownerSid"]?.GetValue<string>();
                    if (reqSid is not null) setup?.CaptureOwnerSid(reqSid);
                    var reply = await DispatchAsync(request!, ct).ConfigureAwait(false);
                    await ReplyAsync(pipe, reply, ct).ConfigureAwait(false);

                    // Only now is it safe to stop the setup loop and let the host start the
                    // real server: the client already has its confirmation.
                    setup?.AnnounceProvisioned();
                }
            }
            catch (IOException) { /* client vanished */ }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                log.LogError(ex, "IPC handler failed");
            }
        }
    }

    private bool Authenticate(string presented)
    {
        var a = Encoding.UTF8.GetBytes(presented);
        return a.Length == _token.Length && CryptographicOperations.FixedTimeEquals(a, _token);
    }

    private async Task<IpcReply> DispatchAsync(IpcEnvelope request, CancellationToken ct)
    {
        try
        {
            if (setup is not null) return DispatchSetup(request);

            if (request.Method.StartsWith("setup.", StringComparison.Ordinal))
            {
                return new IpcReply
                {
                    Id = request.Id, Ok = false, Code = ErrorCodes.SetupAlreadyDone,
                    Error = Strings.IDEAL_est_d_j__configur_14
                };
            }

            if (_pairing is not null && request.Method.StartsWith("pairing.", StringComparison.Ordinal))
            {
                return DispatchPairing(request);
            }

            JsonNode? result = request.Method switch
            {
                "status" => JsonSerializer.SerializeToNode(state.ToDto(), IpcFraming.JsonOptions),
                "document.list" => JsonSerializer.SerializeToNode(
                    documents!.List().Select(DocumentService.ToDto).ToList(), IpcFraming.JsonOptions),
                "document.create" => JsonSerializer.SerializeToNode(
                    DocumentService.ToDto(documents!.Create(
                        ArgString(request, "id") ?? Guid.NewGuid().ToString("N"),
                        RequireArg(request, "title"),
                        ArgString(request, "folder"),
                        ArgString(request, "docType"),
                        "local").ServerDocument), IpcFraming.JsonOptions),
                "document.update" => JsonSerializer.SerializeToNode(
                    DocumentService.ToDto(documents!.Update(
                        RequireArg(request, "id"),
                        ArgString(request, "title"),
                        ArgString(request, "folder"),
                        ArgString(request, "docType"),
                        ArgInt(request, "baseRev"),
                        "local").ServerDocument), IpcFraming.JsonOptions),
                "document.delete" => JsonSerializer.SerializeToNode(
                    DocumentService.ToDto(documents!.Delete(
                        RequireArg(request, "id"), ArgInt(request, "baseRev"), "local").ServerDocument), IpcFraming.JsonOptions),
                "client.list" => JsonSerializer.SerializeToNode(clients!.List().Select(ToDto).ToList(), IpcFraming.JsonOptions),
                "client.create" => JsonSerializer.SerializeToNode(ToDto(clients!.Create(
                    RequireArg(request, "name"), ArgString(request,"email"), ArgString(request,"phone"), ArgString(request,"address"), ArgString(request,"notes"))), IpcFraming.JsonOptions),
                "client.update" => JsonSerializer.SerializeToNode(ToDto(clients!.Update(
                    RequireArg(request,"id"), RequireArg(request,"name"), ArgString(request,"email"), ArgString(request,"phone"), ArgString(request,"address"), ArgString(request,"notes")) ?? throw new KeyNotFoundException("Client introuvable.")), IpcFraming.JsonOptions),
                "client.delete" => JsonSerializer.SerializeToNode(new { deleted = clients!.SoftDelete(RequireArg(request,"id")) }, IpcFraming.JsonOptions),
                "supplier.list" => JsonSerializer.SerializeToNode(suppliers!.List().Select(ToDto).ToList(), IpcFraming.JsonOptions),
                "supplier.create" => JsonSerializer.SerializeToNode(ToDto(suppliers!.Create(
                    RequireArg(request, "name"), ArgString(request,"email"), ArgString(request,"phone"), ArgString(request,"address"), ArgString(request,"notes"))), IpcFraming.JsonOptions),
                "supplier.update" => JsonSerializer.SerializeToNode(ToDto(suppliers!.Update(
                    RequireArg(request,"id"), RequireArg(request,"name"), ArgString(request,"email"), ArgString(request,"phone"), ArgString(request,"address"), ArgString(request,"notes")) ?? throw new KeyNotFoundException("Fournisseur introuvable.")), IpcFraming.JsonOptions),
                "supplier.delete" => JsonSerializer.SerializeToNode(new { deleted = suppliers!.SoftDelete(RequireArg(request,"id")) }, IpcFraming.JsonOptions),
                "employee.list" => JsonSerializer.SerializeToNode(employees!.List(ArgString(request,"search"), ArgString(request,"status")), IpcFraming.JsonOptions),
                "employee.create" => JsonSerializer.SerializeToNode(ToDto(employees!.Create(RequireArg(request,"firstName"),RequireArg(request,"lastName"),ArgString(request,"jobTitle"),ArgString(request,"email"),ArgString(request,"phone"),ArgString(request,"address"),ArgString(request,"emergencyName"),ArgString(request,"emergencyPhone"),ArgString(request,"bankDetails"),ArgString(request,"insuranceDetails"),ArgString(request,"photoBlobId"),ArgString(request,"status") ?? "active",ArgString(request,"notes"))), IpcFraming.JsonOptions),
                "employee.update" => JsonSerializer.SerializeToNode(ToDto(employees!.Update(RequireArg(request,"id"),RequireArg(request,"firstName"),RequireArg(request,"lastName"),ArgString(request,"jobTitle"),ArgString(request,"email"),ArgString(request,"phone"),ArgString(request,"address"),ArgString(request,"emergencyName"),ArgString(request,"emergencyPhone"),ArgString(request,"bankDetails"),ArgString(request,"insuranceDetails"),ArgString(request,"photoBlobId"),ArgString(request,"status") ?? "active",ArgString(request,"notes")) ?? throw new KeyNotFoundException("Employ\u00E9 introuvable.")), IpcFraming.JsonOptions),
                "employee.archive" => JsonSerializer.SerializeToNode(new { archived = employees!.Archive(RequireArg(request,"id")) }, IpcFraming.JsonOptions),
                "site.list" => JsonSerializer.SerializeToNode(sites!.List(ArgString(request,"search"),status:ArgString(request,"status")), IpcFraming.JsonOptions),
                "site.create" => JsonSerializer.SerializeToNode(ToDto(sites!.Create(RequireArg(request,"name"),ArgString(request,"address"),ArgString(request,"city"),ArgString(request,"postalCode"),ArgDouble(request,"latitude"),ArgDouble(request,"longitude"),ArgString(request,"notes"),ArgString(request,"status")??"active",ArgIntOptional(request,"progress")??0)), IpcFraming.JsonOptions),
                "site.update" => JsonSerializer.SerializeToNode(ToDto(sites!.Update(RequireArg(request,"id"),RequireArg(request,"name"),ArgString(request,"address"),ArgString(request,"city"),ArgString(request,"postalCode"),ArgDouble(request,"latitude"),ArgDouble(request,"longitude"),ArgString(request,"notes"),ArgString(request,"status")??"active",ArgIntOptional(request,"progress")??0) ?? throw new KeyNotFoundException("Chantier introuvable.")), IpcFraming.JsonOptions),
                "site.archive" => JsonSerializer.SerializeToNode(new { archived = sites!.Archive(RequireArg(request,"id")) }, IpcFraming.JsonOptions),
                "project.list" => JsonSerializer.SerializeToNode(projects!.List(ArgString(request,"search"),ArgString(request,"status")), IpcFraming.JsonOptions),
                "project.create" => JsonSerializer.SerializeToNode(ToDto(projects!.Create(RequireArg(request,"name"),ArgString(request,"clientId"),ArgString(request,"siteId"),ArgString(request,"managerEmployeeId"),ArgLong(request,"startDateUtc"),ArgLong(request,"endDateUtc"),ArgDouble(request,"budget"),ArgString(request,"currency"),ArgString(request,"status") ?? "planned",ArgIntOptional(request,"progress") ?? 0,ArgString(request,"notes"))), IpcFraming.JsonOptions),
                "project.update" => JsonSerializer.SerializeToNode(ToDto(projects!.Update(RequireArg(request,"id"),RequireArg(request,"name"),ArgString(request,"clientId"),ArgString(request,"siteId"),ArgString(request,"managerEmployeeId"),ArgLong(request,"startDateUtc"),ArgLong(request,"endDateUtc"),ArgDouble(request,"budget"),ArgString(request,"currency"),ArgString(request,"status") ?? "planned",ArgIntOptional(request,"progress") ?? 0,ArgString(request,"notes")) ?? throw new KeyNotFoundException("Projet introuvable.")), IpcFraming.JsonOptions),
                "project.archive" => JsonSerializer.SerializeToNode(new { archived = projects!.Archive(RequireArg(request,"id")) }, IpcFraming.JsonOptions),
                "project.team" => JsonSerializer.SerializeToNode(projects!.Team(RequireArg(request,"projectId")), IpcFraming.JsonOptions),
                "project.team.set" => JsonSerializer.SerializeToNode(SetProjectTeam(request), IpcFraming.JsonOptions),
                "calendar.refresh" => JsonSerializer.SerializeToNode(new { created=calendar!.RefreshBusinessReminders(ArgIntOptional(request,"lookAheadDays")??45) }, IpcFraming.JsonOptions),
                "calendar.rule.list" => JsonSerializer.SerializeToNode(calendar!.ListRules(ArgString(request,"search")).Select(ToDto).ToList(), IpcFraming.JsonOptions),
                "calendar.rule.create" => JsonSerializer.SerializeToNode(ToDto(calendar!.Create(RequireArg(request,"title"),ArgLong(request,"startAtUtc")??throw new ArgumentException("Date de rappel requise."),ArgString(request,"description"),ArgLong(request,"endAtUtc"))), IpcFraming.JsonOptions),
                "calendar.rule.createRecurring" => JsonSerializer.SerializeToNode(ToDto(calendar!.CreateRecurring(RequireArg(request,"title"),ArgLong(request,"startAtUtc")??throw new ArgumentException("Date de rappel requise."),RequireArg(request,"recurrenceRule"),ArgString(request,"timeZoneId")??"UTC",ArgString(request,"description"),ArgLong(request,"endAtUtc"),ArgString(request,"priority")??"normal",ArgString(request,"category"))), IpcFraming.JsonOptions),
                "calendar.rule.update" => JsonSerializer.SerializeToNode(ToDto(calendar!.Update(RequireArg(request,"id"),RequireArg(request,"title"),ArgLong(request,"startAtUtc")??throw new ArgumentException("Date de rappel requise."),ArgString(request,"description"),ArgLong(request,"endAtUtc"))??throw new KeyNotFoundException("Rappel introuvable.")), IpcFraming.JsonOptions),
                "calendar.rule.archive" => JsonSerializer.SerializeToNode(new { archived=calendar!.Archive(RequireArg(request,"id")) }, IpcFraming.JsonOptions),
                "calendar.events" => JsonSerializer.SerializeToNode(calendar!.ListEvents(ArgLong(request,"fromUtc")??0,ArgLong(request,"toUtc")??long.MaxValue,ArgString(request,"status")).Select(ToDto).ToList(), IpcFraming.JsonOptions),
                "calendar.notifications" => JsonSerializer.SerializeToNode(calendar!.Notifications(ArgBool(request,"unreadOnly")??false).Select(ToDto).ToList(), IpcFraming.JsonOptions),
                "calendar.notification.read" => JsonSerializer.SerializeToNode(new { read=calendar!.MarkRead(RequireArg(request,"id")) }, IpcFraming.JsonOptions),
                "calendar.occurrence.complete" => JsonSerializer.SerializeToNode(new { completed=calendar!.Complete(RequireArg(request,"id")) }, IpcFraming.JsonOptions),
                "calendar.occurrence.snooze" => JsonSerializer.SerializeToNode(new { snoozed=calendar!.Snooze(RequireArg(request,"id"),ArgLong(request,"untilUtc")??throw new ArgumentException("Nouvelle \u00E9ch\u00E9ance requise.")) }, IpcFraming.JsonOptions),
                "calendar.occurrence.dismiss" => JsonSerializer.SerializeToNode(new { dismissed=calendar!.Dismiss(RequireArg(request,"id")) }, IpcFraming.JsonOptions),
                "calendar.history" => JsonSerializer.SerializeToNode(calendar!.History(RequireArg(request,"id")).Select(ToDto).ToList(), IpcFraming.JsonOptions),
                "task.list" => JsonSerializer.SerializeToNode(tasks!.List(ArgString(request,"search"),ArgString(request,"status"),ArgString(request,"priority"),ArgString(request,"category"),ArgBool(request,"includeArchived")??false,ArgBool(request,"includeDeleted")??false).Select(ToDto).ToList(), IpcFraming.JsonOptions),
                "task.create" => JsonSerializer.SerializeToNode(ToDto(tasks!.Create(RequireArg(request,"title"),ArgString(request,"description"),ArgLong(request,"dueAtUtc"),ArgString(request,"priority")??"normal",ArgString(request,"category"),ArgString(request,"reminderId"))), IpcFraming.JsonOptions),
                "task.update" => JsonSerializer.SerializeToNode(ToDto(tasks!.Update(RequireArg(request,"id"),RequireArg(request,"title"),ArgString(request,"description"),ArgLong(request,"dueAtUtc"),ArgString(request,"priority")??"normal",ArgString(request,"category"),ArgString(request,"reminderId"))??throw new KeyNotFoundException("Tâche introuvable.")), IpcFraming.JsonOptions),
                "task.complete" => JsonSerializer.SerializeToNode(new { completed=tasks!.Complete(RequireArg(request,"id")) }, IpcFraming.JsonOptions),
                "task.archive" => JsonSerializer.SerializeToNode(new { archived=tasks!.Archive(RequireArg(request,"id")) }, IpcFraming.JsonOptions),
                "task.delete" => JsonSerializer.SerializeToNode(new { deleted=tasks!.Delete(RequireArg(request,"id")) }, IpcFraming.JsonOptions),
                "task.restore" => JsonSerializer.SerializeToNode(new { restored=tasks!.Restore(RequireArg(request,"id")) }, IpcFraming.JsonOptions),
                "task.history" => JsonSerializer.SerializeToNode(tasks!.History(RequireArg(request,"id")).Select(ToDto).ToList(), IpcFraming.JsonOptions),

                "fleet.list" => JsonSerializer.SerializeToNode(fleet!.List(ArgString(request,"type"),ArgString(request,"search"),ArgString(request,"status")).Select(ToDto).ToList(), IpcFraming.JsonOptions),
                "fleet.create" => JsonSerializer.SerializeToNode(ToDto(fleet!.Create(RequireArg(request,"type"),RequireArg(request,"name"),ArgString(request,"registration"),ArgString(request,"make"),ArgString(request,"model"),ArgString(request,"serialNumber"),ArgString(request,"ownershipType")??"company",ArgString(request,"ownerName"),ArgString(request,"assignedEmployeeId"),ArgString(request,"projectId"),ArgString(request,"status")??"available",ArgLong(request,"maintenanceDueUtc"),ArgLong(request,"insuranceExpiryUtc"),ArgLong(request,"inspectionExpiryUtc"),ArgLong(request,"purchaseDateUtc"),ArgDecimal(request,"purchaseValue"),ArgString(request,"notes"))), IpcFraming.JsonOptions),
                "fleet.update" => JsonSerializer.SerializeToNode(ToDto(fleet!.Update(RequireArg(request,"id"),RequireArg(request,"type"),RequireArg(request,"name"),ArgString(request,"registration"),ArgString(request,"make"),ArgString(request,"model"),ArgString(request,"serialNumber"),ArgString(request,"ownershipType")??"company",ArgString(request,"ownerName"),ArgString(request,"assignedEmployeeId"),ArgString(request,"projectId"),ArgString(request,"status")??"available",ArgLong(request,"maintenanceDueUtc"),ArgLong(request,"insuranceExpiryUtc"),ArgLong(request,"inspectionExpiryUtc"),ArgLong(request,"purchaseDateUtc"),ArgDecimal(request,"purchaseValue"),ArgString(request,"notes")) ?? throw new KeyNotFoundException("V\u00E9hicule ou \u00E9quipement introuvable.")), IpcFraming.JsonOptions),
                "fleet.archive" => JsonSerializer.SerializeToNode(new { archived=fleet!.Archive(RequireArg(request,"id")) }, IpcFraming.JsonOptions),
                "fleet.expense.add" => JsonSerializer.SerializeToNode(ToDto(fleet!.AddExpense(RequireArg(request,"assetId"),ArgDecimal(request,"amount")??0m,ArgLong(request,"expenseDateUtc")??DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),RequireArg(request,"category"),ArgString(request,"supplier"),ArgString(request,"notes"))), IpcFraming.JsonOptions),
                "fleet.expense.list" => JsonSerializer.SerializeToNode(fleet!.Expenses(RequireArg(request,"assetId")).Select(ToDto).ToList(), IpcFraming.JsonOptions),
                "finance.tax.get" => JsonSerializer.SerializeToNode(new { rate=finance!.GetTaxRate() }, IpcFraming.JsonOptions),
                "finance.tax.set" => JsonSerializer.SerializeToNode(new { rate=SetFinanceTax(request) }, IpcFraming.JsonOptions),
                "finance.list" => JsonSerializer.SerializeToNode(finance!.List(ArgString(request,"search"),ArgString(request,"type"),ArgString(request,"status")).Select(ToDto).ToList(), IpcFraming.JsonOptions),
                "finance.create" => JsonSerializer.SerializeToNode(ToDto(finance!.Create(RequireArg(request,"type"),RequireArg(request,"clientId"),ArgString(request,"contractId"),ArgString(request,"projectId"),ArgDecimal(request,"htAmount")??0m,ArgDecimal(request,"tvaRate"),ArgString(request,"currency")??"DZD",ArgLong(request,"issuedAtUtc"),ArgLong(request,"dueAtUtc"),ArgString(request,"notes"))), IpcFraming.JsonOptions),
                "finance.update" => JsonSerializer.SerializeToNode(ToDto(finance!.Update(RequireArg(request,"id"),RequireArg(request,"clientId"),ArgString(request,"contractId"),ArgString(request,"projectId"),ArgDecimal(request,"htAmount")??0m,ArgDecimal(request,"tvaRate"),ArgString(request,"currency")??"DZD",ArgLong(request,"issuedAtUtc"),ArgLong(request,"dueAtUtc"),ArgString(request,"notes")) ?? throw new KeyNotFoundException("Document financier introuvable.")), IpcFraming.JsonOptions),
                "finance.issue" => JsonSerializer.SerializeToNode(new { issued=finance!.Issue(RequireArg(request,"id")) }, IpcFraming.JsonOptions),
                "finance.payment.add" => JsonSerializer.SerializeToNode(ToDto(finance!.AddPayment(RequireArg(request,"invoiceId"),ArgDecimal(request,"amount")??0m,ArgLong(request,"paidAtUtc")??DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),ArgString(request,"method"),ArgString(request,"reference"),ArgString(request,"notes"))), IpcFraming.JsonOptions),
                "finance.payment.list" => JsonSerializer.SerializeToNode(finance!.Payments(RequireArg(request,"invoiceId")).Select(ToDto).ToList(), IpcFraming.JsonOptions),
                "finance.line.add" => JsonSerializer.SerializeToNode(ToDto(finance!.AddLine(RequireArg(request,"invoiceId"),RequireArg(request,"description"),ArgDecimal(request,"quantity")??0m,ArgDecimal(request,"unitPriceHt")??0m,ArgIntOptional(request,"position")??0)), IpcFraming.JsonOptions),
                "finance.line.list" => JsonSerializer.SerializeToNode(finance!.Lines(RequireArg(request,"invoiceId")).Select(ToDto).ToList(), IpcFraming.JsonOptions),
                "finance.archive" => JsonSerializer.SerializeToNode(new { archived=finance!.Archive(RequireArg(request,"id")) }, IpcFraming.JsonOptions),
                "contract.list" => JsonSerializer.SerializeToNode(contracts!.List(ArgString(request,"search"),ArgString(request,"status"),sortBy:ArgString(request,"sortBy")??"created",descending:ArgBool(request,"descending")??true).Select(ToDto).ToList(), IpcFraming.JsonOptions),
                "contract.create" => JsonSerializer.SerializeToNode(ToDto(contracts!.Create(RequireArg(request,"title"),ArgString(request,"clientId"),ArgString(request,"projectId"),ArgString(request,"siteId"),ArgString(request,"contractNumber"),ArgString(request,"status")??"draft",ArgDouble(request,"amount"),ArgString(request,"currency")??"DZD",ArgLong(request,"startDateUtc"),ArgLong(request,"endDateUtc"),ArgString(request,"notes"))), IpcFraming.JsonOptions),
                "contract.update" => JsonSerializer.SerializeToNode(ToDto(contracts!.Update(RequireArg(request,"id"),RequireArg(request,"title"),ArgString(request,"clientId"),ArgString(request,"projectId"),ArgString(request,"siteId"),ArgString(request,"contractNumber"),ArgString(request,"status")??"draft",ArgDouble(request,"amount"),ArgString(request,"currency")??"DZD",ArgLong(request,"startDateUtc"),ArgLong(request,"endDateUtc"),ArgString(request,"notes")) ?? throw new KeyNotFoundException("Contrat introuvable.")), IpcFraming.JsonOptions),
                "contract.archive" => JsonSerializer.SerializeToNode(new { archived = contracts!.Archive(RequireArg(request,"id")) }, IpcFraming.JsonOptions),
                "entity.attachment.list" => JsonSerializer.SerializeToNode(entityAttachments!.List(RequireArg(request,"entityType"),RequireArg(request,"entityId")), IpcFraming.JsonOptions),
                "entity.attachment.add" => JsonSerializer.SerializeToNode(AddEntityAttachment(request), IpcFraming.JsonOptions),
                "entity.attachment.download" => JsonSerializer.SerializeToNode(DownloadEntityAttachment(request), IpcFraming.JsonOptions),
                "entity.attachment.delete" => JsonSerializer.SerializeToNode(new { deleted = entityAttachments!.Delete(RequireArg(request,"id"),RequireArg(request,"entityType"),RequireArg(request,"entityId")) }, IpcFraming.JsonOptions),
                "document.count" => JsonSerializer.SerializeToNode(new { count = documents!.Count() }, IpcFraming.JsonOptions),
                "conflict.count" => JsonSerializer.SerializeToNode(new { count = documents!.CountConflicts() }, IpcFraming.JsonOptions),
                "backup.create" => JsonSerializer.SerializeToNode(await backupCommand("create"), IpcFraming.JsonOptions),
                "backup.last" => JsonSerializer.SerializeToNode(new
                {
                    file = state.LastBackupFile,
                    atUtc = state.LastBackupAtUtc,
                    state = state.LastBackupState
                }, IpcFraming.JsonOptions),
                "echo" => request.Args,
                _ => null
            };

            if (result is null)
            {
                return new IpcReply
                {
                    Id = request.Id, Ok = false, Code = ErrorCodes.NotFound,
                    Error = $"Methode inconnue : {request.Method}"
                };
            }

            return new IpcReply { Id = request.Id, Ok = true, Result = result };
        }
        catch (Exception ex)
        {
            log.LogError(ex, "IPC method {Method} failed", request.Method);
            return new IpcReply { Id = request.Id, Ok = false, Code = ErrorCodes.Internal, Error = Environment.GetEnvironmentVariable("IDEAL_TEST_DIAGNOSTICS") == "1" ? ex.ToString() : $"{ex.GetType().Name}: {ex.Message}" };
        }
    }

    private IpcReply DispatchPairing(IpcEnvelope request)
    {
        switch (request.Method)
        {
            case "pairing.begin":
            {
                var result = _pairing!.Begin(ArgString(request, "deviceName"), out var error);
                if(result is null)return Fail(request,ErrorCodes.PairingRejected,error);
                result.ServerFingerprint=state.ServerCertificateFingerprint;result.ServerHost=state.ServerHost;result.ServerPort=state.HttpsPort;result.ServerId=state.ServerId;
                return Ok(request,result);
            }

            case "pairing.claim":
            {
                var result = _pairing!.Claim(
                    ArgString(request, "pairingId"),
                    ArgString(request, "code"),
                    ArgString(request, "sas"),
                    ArgString(request, "deviceName"),
                    out var error);
                if (result is null)
                    return Fail(request, ErrorCodes.PairingRejected, error);

                state.DeviceCount = documents?.CountDevices() ?? state.DeviceCount;
                return Ok(request, result);
            }

            case "pairing.cancel":
            {
                if (!_pairing!.Cancel(ArgString(request, "pairingId"), out var error))
                    return Fail(request, ErrorCodes.PairingRejected, error);
                return Ok(request, new { cancelled = true });
            }

            default:
                return Fail(request, ErrorCodes.NotFound, $"Methode inconnue : {request.Method}");
        }
    }

    /// <summary>First-run surface: no documents, no backups, no sync — only provisioning.</summary>
    private IpcReply DispatchSetup(IpcEnvelope request)
    {
        switch (request.Method)
        {
            case "status":
            {
                var status = setup!.Status();
                return Ok(request, new ServerStatusDto
                {
                    ServerId = status.ServerId,
                    Version = state.Version,
                    ProtocolVersion = Protocol.Version,
                    ServiceRunning = true,
                    DataDirectory = status.DataDirectory,
                    DatabaseState = "en attente de configuration",
                    SetupState = status.State
                });
            }

            case "setup.status":
                return Ok(request, setup!.Status());

            case "setup.begin":
            {
                var result = setup!.Begin(ArgString(request, "passphrase"), ArgString(request, "confirmation"), out var error);
                return result is null
                    ? Fail(request, ErrorCodes.SetupRejected, error)
                    : Ok(request, result);
            }

            case "setup.confirm":
            {
                if (!setup!.Confirm(ArgString(request, "setupId"), ArgString(request, "code"), out var error))
                    return Fail(request, ErrorCodes.SetupRejected, error);

                return Ok(request, new SetupConfirmResultDto
                {
                    Ok = true,
                    ServerId = setup.Status().ServerId,
                    Message = "Configuration terminee."
                });
            }

            case "setup.cancel":
            {
                if (!setup!.Cancel(ArgString(request, "setupId"), out var error))
                    return Fail(request, ErrorCodes.SetupRejected, error);

                return Ok(request, new { cancelled = true });
            }

            default:
                return Fail(request, ErrorCodes.SetupRequired,
                    "Le serveur doit etre configure avant toute autre operation.");
        }
    }

    private static string? ArgString(IpcEnvelope request, string name) =>
        request.Args?[name]?.GetValue<string>();
    private static int? ArgIntOptional(IpcEnvelope r,string n)=>r.Args?[n] is null?null:r.Args[n]!.GetValue<int>();
    private static long? ArgLong(IpcEnvelope r,string n)=>r.Args?[n] is null?null:r.Args[n]!.GetValue<long>();
    private static double? ArgDouble(IpcEnvelope r,string n)=>r.Args?[n] is null?null:r.Args[n]!.GetValue<double>();

    private static ClientDto ToDto(ClientRecord r) => new() { Id=r.Id, Name=r.Name, Email=r.Email, Phone=r.Phone, Address=r.Address, Notes=r.Notes, CreatedAtUtc=r.CreatedAtUtc, UpdatedAtUtc=r.UpdatedAtUtc, DeletedAtUtc=r.DeletedAtUtc };
    private static SupplierDto ToDto(SupplierRecord r) => new() { Id=r.Id, Name=r.Name, Email=r.Email, Phone=r.Phone, Address=r.Address, Notes=r.Notes, CreatedAtUtc=r.CreatedAtUtc, UpdatedAtUtc=r.UpdatedAtUtc, DeletedAtUtc=r.DeletedAtUtc };
    private static EmployeeDto ToDto(EmployeeRecord r) => new() { Id=r.Id, FirstName=r.FirstName, LastName=r.LastName, JobTitle=r.JobTitle, Email=r.Email, Phone=r.Phone, Address=r.Address, EmergencyName=r.EmergencyName, EmergencyPhone=r.EmergencyPhone, BankDetails=r.BankDetails, InsuranceDetails=r.InsuranceDetails, PhotoBlobId=r.PhotoBlobId, Status=r.Status, Notes=r.Notes, CreatedAtUtc=r.CreatedAtUtc, UpdatedAtUtc=r.UpdatedAtUtc, DeletedAtUtc=r.DeletedAtUtc };
    private object AddEntityAttachment(IpcEnvelope request)
    {
        var encoded=RequireArg(request,"contentBase64");
        byte[] content;
        try{content=Convert.FromBase64String(encoded);}catch(FormatException){throw new ArgumentException("Attachment content is not valid base64.");}
        if(content.Length>5*1024*1024)throw new ArgumentOutOfRangeException(nameof(content),"Attachment limit is 5 MB.");
        return entityAttachments!.Add(RequireArg(request,"entityType"),RequireArg(request,"entityId"),RequireArg(request,"name"),content,ArgString(request,"mime"),"local");
    }

    private object DownloadEntityAttachment(IpcEnvelope request)
    {
        var result=entityAttachments!.Download(RequireArg(request,"id"),RequireArg(request,"entityType"),RequireArg(request,"entityId"))
            ?? throw new KeyNotFoundException("Attachment introuvable.");
        return new { attachment=result.Attachment, contentBase64=Convert.ToBase64String(result.Content) };
    }

    private object SetProjectTeam(IpcEnvelope request)
    {
        var projectId = RequireArg(request, "projectId");
        if (request.Args?["members"] is not JsonArray nodes)
            throw new ArgumentException("La liste des membres de l'\u00E9quipe est obligatoire.");
        var members = new List<(string EmployeeId, string? Role, bool IsLeader)>();
        foreach (var node in nodes)
        {
            if (node is not JsonObject member)
                throw new ArgumentException("Format de membre d'\u00E9quipe invalide.");
            var employeeId = member["employeeId"]?.GetValue<string>() ?? "";
            var role = member["role"]?.GetValue<string>();
            var isLeader = member["isLeader"]?.GetValue<bool>() ?? false;
            members.Add((employeeId, role, isLeader));
        }
        projects!.SetTeam(projectId, members);
        return new { projectId, memberCount = members.Count, updated = true };
    }

    private decimal SetFinanceTax(IpcEnvelope request){finance!.SetTaxRate(ArgDecimal(request,"rate")??throw new ArgumentException("Taux TVA requis."));return finance.GetTaxRate();}
    private static CalendarReminderDto ToDto(CalendarReminderRecord r)=>new(){Id=r.Id,Title=r.Title,Description=r.Description,StartAtUtc=r.StartAtUtc,EndAtUtc=r.EndAtUtc,SourceType=r.SourceType,SourceId=r.SourceId,EventType=r.EventType,CreatedAtUtc=r.CreatedAtUtc,UpdatedAtUtc=r.UpdatedAtUtc,DeletedAtUtc=r.DeletedAtUtc,Rrule=r.Rrule,TimeZoneId=r.TimeZoneId,Priority=r.Priority,Category=r.Category,LabelsJson=r.LabelsJson};
    private static CalendarEventDto ToDto(CalendarEventRecord r)=>new(){OccurrenceId=r.OccurrenceId,RuleId=r.RuleId,Title=r.Title,Description=r.Description,DueAtUtc=r.DueAtUtc,Status=r.Status,SnoozedUntilUtc=r.SnoozedUntilUtc,SourceType=r.SourceType,SourceId=r.SourceId,EventType=r.EventType,NotificationId=r.NotificationId,NotificationStatus=r.NotificationStatus};
    private static NotificationDto ToDto(NotificationRecord r)=>new(){Id=r.Id,OccurrenceId=r.OccurrenceId,Title=r.Title,Body=r.Body,DueAtUtc=r.DueAtUtc,Status=r.Status,ReadAtUtc=r.ReadAtUtc,CreatedAtUtc=r.CreatedAtUtc};
    private static TaskDto ToDto(TaskRecord r)=>new(){Id=r.Id,Title=r.Title,Description=r.Description,DueAtUtc=r.DueAtUtc,Priority=r.Priority,Category=r.Category,Status=r.Status,ReminderId=r.ReminderId,CreatedAtUtc=r.CreatedAtUtc,UpdatedAtUtc=r.UpdatedAtUtc,CompletedAtUtc=r.CompletedAtUtc,ArchivedAtUtc=r.ArchivedAtUtc,DeletedAtUtc=r.DeletedAtUtc};
    private static TaskHistoryDto ToDto(TaskHistoryRecord r)=>new(){Id=r.Id,TaskId=r.TaskId,Action=r.Action,DetailsJson=r.DetailsJson,CreatedAtUtc=r.CreatedAtUtc};
    private static ReminderHistoryDto ToDto(ReminderHistoryRecord r)=>new(){Id=r.Id,RuleId=r.RuleId,OccurrenceId=r.OccurrenceId,Action=r.Action,DetailsJson=r.DetailsJson,CreatedAtUtc=r.CreatedAtUtc};
    private static FleetAssetDto ToDto(FleetAssetRecord r)=>new(){Id=r.Id,AssetType=r.AssetType,Name=r.Name,Registration=r.Registration,Make=r.Make,Model=r.Model,SerialNumber=r.SerialNumber,OwnershipType=r.OwnershipType,OwnerName=r.OwnerName,AssignedEmployeeId=r.AssignedEmployeeId,ProjectId=r.ProjectId,Status=r.Status,MaintenanceDueUtc=r.MaintenanceDueUtc,InsuranceExpiryUtc=r.InsuranceExpiryUtc,InspectionExpiryUtc=r.InspectionExpiryUtc,PurchaseDateUtc=r.PurchaseDateUtc,PurchaseValue=r.PurchaseValue,Notes=r.Notes,CreatedAtUtc=r.CreatedAtUtc,UpdatedAtUtc=r.UpdatedAtUtc,DeletedAtUtc=r.DeletedAtUtc};
    private static AssetExpenseDto ToDto(AssetExpenseRecord r)=>new(){Id=r.Id,AssetId=r.AssetId,Amount=r.Amount,ExpenseDateUtc=r.ExpenseDateUtc,Category=r.Category,Supplier=r.Supplier,Notes=r.Notes,CreatedAtUtc=r.CreatedAtUtc};
    private static FinancialInvoiceDto ToDto(FinancialInvoiceRecord r)=>new(){Id=r.Id,InvoiceType=r.InvoiceType,InvoiceNumber=r.InvoiceNumber,ClientId=r.ClientId,ContractId=r.ContractId,ProjectId=r.ProjectId,Status=r.Status,HtAmount=r.HtAmount,TvaRate=r.TvaRate,TvaAmount=r.TvaAmount,TtcAmount=r.TtcAmount,PaidAmount=r.PaidAmount,OutstandingAmount=r.OutstandingAmount,Currency=r.Currency,IssuedAtUtc=r.IssuedAtUtc,DueAtUtc=r.DueAtUtc,Notes=r.Notes,CreatedAtUtc=r.CreatedAtUtc,UpdatedAtUtc=r.UpdatedAtUtc,DeletedAtUtc=r.DeletedAtUtc};
    private static InvoicePaymentDto ToDto(InvoicePaymentRecord r)=>new(){Id=r.Id,InvoiceId=r.InvoiceId,Amount=r.Amount,PaidAtUtc=r.PaidAtUtc,Method=r.Method,Reference=r.Reference,Notes=r.Notes,CreatedAtUtc=r.CreatedAtUtc};
    private static InvoiceLineDto ToDto(InvoiceLineRecord r)=>new(){Id=r.Id,InvoiceId=r.InvoiceId,Description=r.Description,Quantity=r.Quantity,UnitPriceHt=r.UnitPriceHt,LineTotalHt=r.LineTotalHt,Position=r.Position};
    private static ContractDto ToDto(ContractRecord r) => new() { Id=r.Id, ContractNumber=r.ContractNumber, ClientId=r.ClientId, ProjectId=r.ProjectId, SiteId=r.SiteId, Title=r.Title, Status=r.Status, Amount=r.Amount, Currency=r.Currency, StartDateUtc=r.StartDateUtc, EndDateUtc=r.EndDateUtc, Notes=r.Notes, CreatedAtUtc=r.CreatedAtUtc, UpdatedAtUtc=r.UpdatedAtUtc, DeletedAtUtc=r.DeletedAtUtc };
    private static ConstructionSiteDto ToDto(ConstructionSiteRecord r) => new() { Id=r.Id, Name=r.Name, Address=r.Address, City=r.City, PostalCode=r.PostalCode, Latitude=r.Latitude, Longitude=r.Longitude, Notes=r.Notes, Status=r.Status, Progress=r.Progress, CreatedAtUtc=r.CreatedAtUtc, UpdatedAtUtc=r.UpdatedAtUtc, DeletedAtUtc=r.DeletedAtUtc };
    private static ProjectDto ToDto(ProjectRecord r) => new() { Id=r.Id, Name=r.Name, ClientId=r.ClientId, SiteId=r.SiteId, ManagerEmployeeId=r.ManagerEmployeeId, StartDateUtc=r.StartDateUtc, EndDateUtc=r.EndDateUtc, Budget=r.Budget, Currency=r.Currency, Status=r.Status, Progress=r.Progress, Notes=r.Notes, CreatedAtUtc=r.CreatedAtUtc, UpdatedAtUtc=r.UpdatedAtUtc, DeletedAtUtc=r.DeletedAtUtc };
    private static string RequireArg(IpcEnvelope request, string name) =>
        ArgString(request, name) is { Length: > 0 } value
            ? value
            : throw new ArgumentException($"Argument requis : {name}");

    private static bool? ArgBool(IpcEnvelope request,string name)=>request.Args?[name]?.GetValue<bool>();
    private static decimal? ArgDecimal(IpcEnvelope request,string name)=>request.Args?[name] is null?null:request.Args[name]!.GetValue<decimal>();

    private static int ArgInt(IpcEnvelope request, string name) =>
        request.Args?[name]?.GetValue<int>() ?? throw new ArgumentException($"Argument requis : {name}");

    private static IpcReply Ok(IpcEnvelope request, object result) => new()
    {
        Id = request.Id,
        Ok = true,
        Result = JsonSerializer.SerializeToNode(result, IpcFraming.JsonOptions)
    };

    private static IpcReply Fail(IpcEnvelope request, string code, string? error) => new()
    {
        Id = request.Id, Ok = false, Code = code, Error = error
    };

    private static async Task ReplyAsync(Stream stream, IpcReply reply, CancellationToken ct)
    {
        await IpcFraming.WriteAsync(stream, JsonSerializer.Serialize(reply, IpcFraming.JsonOptions), ct).ConfigureAwait(false);
    }
}
