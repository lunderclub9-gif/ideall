using System.Text;
using System.Text.Json.Nodes;
using Ideal.Contracts;
using Ideal.Data;
using Ideal.Ipc;
using Ideal.Server;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Ideal.Tests;

/// <summary>
/// Proves the desktop channel end to end: token authentication, status retrieval and
/// rejection of a wrong token. On this Linux host NamedPipeServerStream is backed by Unix
/// domain sockets, so the Windows ACL layer is NOT exercised here (see PHASE0_RESULTS.md).
/// </summary>
public sealed class IpcTests : IDisposable
{
    private readonly TempDatabase _db = new();
    private readonly string _dataDir;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _serverTask;
    private readonly ClientService _clients;
    private readonly SupplierService _suppliers;
    private readonly EmployeeService _employees;
    private readonly ConstructionSiteService _sites;
    private readonly ProjectService _projects;
    private readonly EntityAttachmentService _attachments;
    private readonly ContractService _contracts;
    private readonly InvoiceFinancialService _finance;
    private readonly FleetAssetService _fleet;
    private readonly CalendarService _calendar;
    private readonly TaskService _tasks;
    private const string Token = "phase0-test-token-0123456789";

    public IpcTests()
    {
        _dataDir = _db.Directory;
        Directory.CreateDirectory(Path.Combine(_dataDir, "keys"));
        File.WriteAllText(Path.Combine(_dataDir, "keys", "ipc.token"), Token);
        Environment.SetEnvironmentVariable("IDEAL_DATA_DIR", _dataDir);
        Environment.SetEnvironmentVariable("IDEAL_TEST_DIAGNOSTICS", "1");

        _db.Documents.Create("doc-1", "Contrat A", "Clients", "Contrat", "device-a");
        _clients = new ClientService(_db.Factory);
        _suppliers = new SupplierService(_db.Factory);
        _employees = new EmployeeService(_db.Factory);
        _sites = new ConstructionSiteService(_db.Factory);
        _projects = new ProjectService(_db.Factory);
        var blobs = new BlobStore(_db.Factory, _db.Directory, _db.Key);
        _attachments = new EntityAttachmentService(_db.Factory, blobs);
        _contracts = new ContractService(_db.Factory);
        _finance = new InvoiceFinancialService(_db.Factory);
        _fleet = new FleetAssetService(_db.Factory);
        _calendar = new CalendarService(_db.Factory);
        _tasks = new TaskService(_db.Factory);

        var state = new ServerState { ServerId = "test-server", HttpsPort = 8443, DataDirectory = _dataDir, DocumentCount = 1 };
        var server = new IpcServer(state, _db.Documents,
            () => Encoding.UTF8.GetBytes(Token),
            _ => Task.FromResult<object?>(null),
            NullLogger<IpcServer>.Instance,
            clients: _clients,
            suppliers: _suppliers,
            employees: _employees,
            sites: _sites,
            projects: _projects,
            entityAttachments: _attachments,
            contracts: _contracts,
            finance: _finance,
            fleet: _fleet,
            calendar: _calendar,
            tasks: _tasks);

        _serverTask = server.RunAsync(_cts.Token);
    }

    [Fact]
    public async Task Contracts_and_encrypted_attachments_work_through_authenticated_ipc()
    {
        using var client=new IpcClient();
        await client.ConnectAsync(4000);
        var contract=await client.CallAsync<ContractDto>("contract.create",new JsonObject
        {
            ["title"]="Contrat sablage IPC",["status"]="active",["amount"]=250000,["currency"]="DZD"
        });
        Assert.NotNull(contract);
        Assert.StartsWith("CTR-",contract!.ContractNumber);
        var update=await client.CallAsync<ContractDto>("contract.update",new JsonObject
        {
            ["id"]=contract.Id,["title"]="Contrat sablage IPC",["status"]="completed",["amount"]=250000,["currency"]="DZD",["contractNumber"]=contract.ContractNumber
        });
        Assert.Equal("completed",update!.Status);
        var filtered=await client.CallAsync<List<ContractDto>>("contract.list",new JsonObject{["status"]="completed",["sortBy"]="title"});
        Assert.Single(filtered!);
        var bytes=Encoding.UTF8.GetBytes("contract attachment");
        var attachment=await client.CallAsync<EntityAttachmentDto>("entity.attachment.add",new JsonObject
        {
            ["entityType"]="contract",["entityId"]=contract.Id,["name"]="signed.txt",["mime"]="text/plain",["contentBase64"]=Convert.ToBase64String(bytes)
        });
        Assert.NotNull(attachment);
        var downloaded=await client.CallAsync<JsonObject>("entity.attachment.download",new JsonObject
        {
            ["id"]=attachment!.Id,["entityType"]="contract",["entityId"]=contract.Id
        });
        Assert.Equal(Convert.ToBase64String(bytes),downloaded!["contentBase64"]!.GetValue<string>());
        await client.CallAsync<object>("entity.attachment.delete",new JsonObject
        {
            ["id"]=attachment.Id,["entityType"]="contract",["entityId"]=contract.Id
        });
        await client.CallAsync<object>("contract.archive",new JsonObject{["id"]=contract.Id});
        Assert.Empty(await client.CallAsync<List<ContractDto>>("contract.list"));
    }

    [Fact]
    public async Task Financial_documents_and_partial_payments_work_through_authenticated_ipc()
    {
        using var client=new IpcClient();
        await client.ConnectAsync(4000);
        var customer=await client.CallAsync<ClientDto>("client.create",new JsonObject{["name"]="Client facture IPC"});
        Assert.NotNull(customer);
        var invoice=await client.CallAsync<FinancialInvoiceDto>("finance.create",new JsonObject
        {
            ["type"]="invoice",["clientId"]=customer!.Id,["htAmount"]=1000m,["tvaRate"]=19m,["currency"]="DZD"
        });
        Assert.NotNull(invoice);
        Assert.Equal(1190m,invoice!.TtcAmount);
        await client.CallAsync<object>("finance.issue",new JsonObject{["id"]=invoice.Id});
        await client.CallAsync<InvoicePaymentDto>("finance.payment.add",new JsonObject
        {
            ["invoiceId"]=invoice.Id,["amount"]=400m,["paidAtUtc"]=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),["method"]="virement"
        });
        var refreshed=await client.CallAsync<List<FinancialInvoiceDto>>("finance.list",new JsonObject{["type"]="invoice",["status"]="partial"});
        Assert.Single(refreshed!);
        Assert.Equal(790m,refreshed![0].OutstandingAmount);
        var payments=await client.CallAsync<List<InvoicePaymentDto>>("finance.payment.list",new JsonObject{["invoiceId"]=invoice.Id});
        Assert.Single(payments!);
        var rate=await client.CallAsync<JsonObject>("finance.tax.set",new JsonObject{["rate"]=9m});
        Assert.Equal(9m,rate!["rate"]!.GetValue<decimal>());
    }

    [Fact]
    public async Task Fleet_assets_and_expenses_work_through_authenticated_ipc()
    {
        using var client=new IpcClient();await client.ConnectAsync(4000);
        var employee=await client.CallAsync<EmployeeDto>("employee.create",new JsonObject{["firstName"]="Nora",["lastName"]="Chauffeur"});
        var asset=await client.CallAsync<FleetAssetDto>("fleet.create",new JsonObject
        {
            ["type"]="vehicle",["name"]="Camion chantier",["registration"]="123-456-16",["ownershipType"]="company",
            ["assignedEmployeeId"]=employee!.Id,["status"]="available"
        });
        Assert.NotNull(asset);Assert.Equal(employee.Id,asset!.AssignedEmployeeId);
        var expense=await client.CallAsync<AssetExpenseDto>("fleet.expense.add",new JsonObject
        {
            ["assetId"]=asset.Id,["amount"]=2500m,["category"]="maintenance",["expenseDateUtc"]=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
        });
        Assert.Equal(2500m,expense!.Amount);
        var attached=await client.CallAsync<EntityAttachmentDto>("entity.attachment.add",new JsonObject
        {
            ["entityType"]="vehicle",["entityId"]=asset.Id,["name"]="assurance.txt",["mime"]="text/plain",
            ["contentBase64"]=Convert.ToBase64String(Encoding.UTF8.GetBytes("assurance véhicule"))
        });
        Assert.NotNull(attached);
        var equipment=await client.CallAsync<FleetAssetDto>("fleet.create",new JsonObject
        {
            ["type"]="equipment",["name"]="Ponceuse orbitale",["serialNumber"]="SN-1001",["ownershipType"]="company"
        });
        Assert.NotNull(equipment);
        var list=await client.CallAsync<List<FleetAssetDto>>("fleet.list",new JsonObject{["type"]="equipment"});
        Assert.Single(list!);
        await client.CallAsync<object>("fleet.archive",new JsonObject{["id"]=asset.Id});
    }

    [Fact]
    public async Task Calendar_reminders_and_notifications_work_through_authenticated_ipc()
    {
        using var client=new IpcClient();await client.ConnectAsync(4000);
        var now=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var reminder=await client.CallAsync<CalendarReminderDto>("calendar.rule.create",new JsonObject
        {
            ["title"]="Contrôle matériel",["description"]="Vérifier le compresseur",["startAtUtc"]=now+3600000
        });
        Assert.NotNull(reminder);
        var events=await client.CallAsync<List<CalendarEventDto>>("calendar.events",new JsonObject{["fromUtc"]=now,["toUtc"]=now+86400000});
        Assert.Contains(events!,x=>x.RuleId==reminder!.Id);
        var notifications=await client.CallAsync<List<NotificationDto>>("calendar.notifications",new JsonObject{["unreadOnly"]=true});
        var notification=Assert.Single(notifications!);
        await client.CallAsync<object>("calendar.notification.read",new JsonObject{["id"]=notification.Id});
        var complete=await client.CallAsync<JsonObject>("calendar.occurrence.complete",new JsonObject{["id"]=notification.OccurrenceId});
        Assert.True(complete!["completed"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Client_authenticates_and_reads_status()
    {
        using var client = new IpcClient();
        await client.ConnectAsync(4000);

        var status = await client.StatusAsync();

        Assert.NotNull(status);
        Assert.Equal("test-server", status!.ServerId);
        Assert.Equal(Protocol.Version, status.ProtocolVersion);
        Assert.Equal(8443, status.HttpsPort);
    }

    [Fact]
    public async Task Client_lists_documents_without_touching_the_database()
    {
        using var client = new IpcClient();
        await client.ConnectAsync(4000);

        var documents = await client.CallAsync<List<DocumentDto>>("document.list");

        Assert.NotNull(documents);
        Assert.Contains(documents!, d => d.Title == "Contrat A");
    }

    [Fact]
    public async Task Employee_project_team_and_entity_attachments_work_through_authenticated_ipc()
    {
        using var client = new IpcClient();
        await client.ConnectAsync(4000);

        var leader = await client.CallAsync<EmployeeDto>("employee.create", new JsonObject
        {
            ["firstName"]="Lina",["lastName"]="Chef",["status"]="active",["email"]="lina@example.test"
        });
        var worker = await client.CallAsync<EmployeeDto>("employee.create", new JsonObject
        {
            ["firstName"]="Sami",["lastName"]="Ouvrier",["status"]="active"
        });
        Assert.NotNull(leader);
        Assert.NotNull(worker);

        var site = await client.CallAsync<ConstructionSiteDto>("site.create", new JsonObject
        {
            ["name"]="Chantier IPC",["city"]="Bejaia",["status"]="active",["progress"]=15
        });
        Assert.NotNull(site);
        var updatedSite = await client.CallAsync<ConstructionSiteDto>("site.update", new JsonObject
        {
            ["id"]=site!.Id,["name"]="Chantier IPC",["city"]="Bejaia",["status"]="paused",["progress"]=65
        });
        Assert.Equal("paused", updatedSite!.Status);
        Assert.Equal(65, updatedSite.Progress);
        var filteredSites = await client.CallAsync<List<ConstructionSiteDto>>("site.list", new JsonObject { ["status"]="paused" });
        Assert.Single(filteredSites!);

        var project = await client.CallAsync<ProjectDto>("project.create", new JsonObject
        {
            ["name"]="Projet IPC",["budget"]=125000,["currency"]="DZD",["status"]="active",["progress"]=20
        });
        Assert.NotNull(project);

        var members = new JsonArray
        {
            new JsonObject { ["employeeId"]=leader!.Id,["role"]="Chef",["isLeader"]=true },
            new JsonObject { ["employeeId"]=worker!.Id,["role"]="Applicateur",["isLeader"]=false }
        };
        await client.CallAsync<object>("project.team.set", new JsonObject { ["projectId"]=project!.Id,["members"]=members });
        var team = await client.CallAsync<List<ProjectTeamMemberDto>>("project.team", new JsonObject { ["projectId"]=project.Id });
        Assert.Equal(2, team!.Count);
        Assert.Single(team, x => x.IsLeader);

        var payload=Encoding.UTF8.GetBytes("piece jointe via IPC");
        var attachment=await client.CallAsync<EntityAttachmentDto>("entity.attachment.add",new JsonObject
        {
            ["entityType"]="employee",["entityId"]=leader.Id,["name"]="attestation.txt",
            ["mime"]="text/plain",["contentBase64"]=Convert.ToBase64String(payload)
        });
        Assert.NotNull(attachment);
        var listed=await client.CallAsync<List<EntityAttachmentDto>>("entity.attachment.list",new JsonObject
        {
            ["entityType"]="employee",["entityId"]=leader.Id
        });
        Assert.Single(listed!);
        var downloaded=await client.CallAsync<JsonObject>("entity.attachment.download",new JsonObject
        {
            ["id"]=attachment!.Id,["entityType"]="employee",["entityId"]=leader.Id
        });
        Assert.Equal(payload,Convert.FromBase64String(downloaded!["contentBase64"]!.GetValue<string>()));
        await client.CallAsync<object>("entity.attachment.delete",new JsonObject
        {
            ["id"]=attachment.Id,["entityType"]="employee",["entityId"]=leader.Id
        });
        Assert.Empty(await client.CallAsync<List<EntityAttachmentDto>>("entity.attachment.list",new JsonObject
        {
            ["entityType"]="employee",["entityId"]=leader.Id
        })??new());
    }

    [Fact]
    public async Task Tasks_are_managed_through_authenticated_ipc()
    {
        using var client = new IpcClient();
        await client.ConnectAsync(4000);
        var task = await client.CallAsync<TaskDto>("task.create", new JsonObject
        {
            ["title"] = "Préparer réunion",
            ["description"] = "Finaliser les documents",
            ["priority"] = "high",
            ["category"] = "Personnel"
        });
        Assert.NotNull(task);
        Assert.Equal("open", task!.Status);
        var updated = await client.CallAsync<TaskDto>("task.update", new JsonObject
        {
            ["id"] = task.Id,
            ["title"] = "Réunion prête",
            ["priority"] = "urgent",
            ["category"] = "Personnel"
        });
        Assert.Equal("urgent", updated!.Priority);
        var filtered = await client.CallAsync<List<TaskDto>>("task.list", new JsonObject
        {
            ["search"] = "prête",
            ["priority"] = "urgent"
        });
        Assert.Single(filtered!);
        await client.CallAsync<object>("task.complete", new JsonObject { ["id"] = task.Id });
        var history = await client.CallAsync<List<TaskHistoryDto>>("task.history", new JsonObject { ["id"] = task.Id });
        Assert.Contains(history!, x => x.Action == "completed");
        await client.CallAsync<object>("task.archive", new JsonObject { ["id"] = task.Id });
        await client.CallAsync<object>("task.restore", new JsonObject { ["id"] = task.Id });
        Assert.Single(await client.CallAsync<List<TaskDto>>("task.list") ?? new());
    }


    [Fact]
    public async Task Recurring_reminders_are_created_through_authenticated_ipc()
    {
        using var client = new IpcClient();
        await client.ConnectAsync(4000);
        var start = DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeMilliseconds();
        var reminder = await client.CallAsync<CalendarReminderDto>("calendar.rule.createRecurring", new JsonObject
        {
            ["title"] = "Weekly reminder",
            ["startAtUtc"] = start,
            ["recurrenceRule"] = "FREQ=WEEKLY;BYDAY=MO,WE",
            ["timeZoneId"] = "UTC",
            ["priority"] = "high"
        });
        Assert.NotNull(reminder);
        Assert.Equal("FREQ=WEEKLY;BYDAY=MO,WE", reminder!.Rrule);
        Assert.Equal("UTC", reminder.TimeZoneId);
        Assert.Equal("high", reminder.Priority);
        var created = _calendar.MaterializeRecurringOccurrences(start, start + 8 * 24 * 60 * 60 * 1000);
        Assert.Equal(3, created);
    }

    [Fact]
    public async Task Wrong_token_is_refused()
    {
        using var client = new IpcClient("mauvais-jeton");
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => client.ConnectAsync(4000));
    }

    [Fact]
    public async Task Unknown_method_returns_error_code_not_crash()
    {
        using var client = new IpcClient();
        await client.ConnectAsync(4000);

        var reply = await client.CallAsync("inexistant");

        Assert.False(reply.Ok);
        Assert.Equal(ErrorCodes.NotFound, reply.Code);
    }

    public void Dispose()
    {
        _cts.Cancel();
        try { _serverTask.Wait(TimeSpan.FromSeconds(2)); } catch (AggregateException) { }
        Environment.SetEnvironmentVariable("IDEAL_DATA_DIR", null);
        _db.Dispose();
        _cts.Dispose();
    }
}
