using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Documents;
using System.Windows.Media;
using System.Diagnostics;
using Microsoft.Win32;
using Ideal.Contracts;
using Ideal.Ipc;

namespace Ideal.Desktop;

public sealed class TeamMemberEditorRow
{
    public string EmployeeId { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public bool IsMember { get; set; }
    public string? Role { get; set; }
    public bool IsLeader { get; set; }
}

public partial class BusinessManagementWindow : Window
{
    private string? _employeeId;
    private string? _siteId;
    private string? _projectId;
    private string? _contractId;
    private string? _financeId;
    private string? _fleetId;
    private string? _fleetType;
    private string? _calendarRuleId;
    private string? _calendarOccurrenceId;
    private string? _calendarNotificationId;
    private string? _taskId;
    private List<EmployeeDto> _employees = new();
    private readonly ObservableCollection<TeamMemberEditorRow> _teamRows = new();

    public BusinessManagementWindow()
    {
        InitializeComponent();
        TeamGrid.ItemsSource = _teamRows;
        Loaded += async (_, _) => await ReloadAllAsync();
    }

    private async Task<IpcClient> ConnectAsync()
    {
        var client = new IpcClient();
        await client.ConnectAsync(2000);
        return client;
    }

    public void SelectV1Section(string section)
    {
        var targetHeader = section is "Rappels" or "Calendrier" ? "Agenda & rappels" : section;
        var target = BusinessTabs.Items.OfType<TabItem>()
            .FirstOrDefault(item => string.Equals(item.Header?.ToString(), targetHeader, StringComparison.Ordinal));
        if (target is not null) BusinessTabs.SelectedItem = target;
    }

    private async Task ReloadAllAsync()
    {
        try
        {
            using var client = await ConnectAsync();
            await LoadEmployeesAsync(client);
            await LoadSitesAsync(client);
            await LoadProjectsAsync(client);
            await LoadContractsAsync(client);
            await LoadFinanceAsync(client);
            await LoadFinanceTaxAsync(client);
            await LoadFleetAsync(client);
            await LoadCalendarAsync(client);
            await LoadTasksAsync(client);
            BusinessFeedback.Text = "Donn\u00E9es actualis\u00E9es depuis la base locale.";
        }
        catch (Exception ex) { BusinessFeedback.Text = "Connexion impossible : " + ex.Message; }
    }

    private async Task LoadEmployeesAsync(IpcClient client)
    {
        var status = (EmployeeFilter.SelectedItem as System.Windows.Controls.ComboBoxItem)?.Tag?.ToString();
        _employees = await client.CallAsync<List<EmployeeDto>>("employee.list", new JsonObject
        {
            ["search"] = EmployeeSearch.Text.Trim(),
            ["status"] = status ?? ""
        }) ?? new();
        EmployeeGrid.ItemsSource = _employees;
    }

    private async Task LoadSitesAsync(IpcClient client)
    {
        SiteGrid.ItemsSource = await client.CallAsync<List<ConstructionSiteDto>>("site.list",
            new JsonObject { ["search"] = SiteSearch.Text.Trim(), ["status"] = SelectedTag(SiteFilter, "") }) ?? new();
    }

    private async Task LoadProjectsAsync(IpcClient client)
    {
        ProjectGrid.ItemsSource = await client.CallAsync<List<ProjectDto>>("project.list",
            new JsonObject { ["search"] = ProjectSearch.Text.Trim(), ["status"] = SelectedTag(ProjectFilter, "") }) ?? new();
    }

    private async Task LoadCalendarAsync(IpcClient client)
    {
        var now=DateTimeOffset.Now.Date;var from=now.AddDays(-30);var to=now.AddDays(90);
        if(TryDate(CalendarFrom.Text,out var fromValue)&&fromValue.HasValue)from=DateTimeOffset.FromUnixTimeMilliseconds(fromValue.Value).LocalDateTime.Date;
        else CalendarFrom.Text=from.ToString("yyyy-MM-dd");
        if(TryDate(CalendarTo.Text,out var toValue)&&toValue.HasValue)to=DateTimeOffset.FromUnixTimeMilliseconds(toValue.Value).LocalDateTime.Date;
        else CalendarTo.Text=to.ToString("yyyy-MM-dd");
        if(to<from)throw new ArgumentException("La fin de p\u00E9riode doit suivre le d\u00E9but.");
        await client.CallAsync<JsonObject>("calendar.refresh",new JsonObject{["lookAheadDays"]=90});
        CalendarGrid.ItemsSource=await client.CallAsync<List<CalendarEventDto>>("calendar.events",new JsonObject
        {["fromUtc"]=new DateTimeOffset(from,TimeZoneInfo.Local.GetUtcOffset(from)).ToUnixTimeMilliseconds(),
         ["toUtc"]=new DateTimeOffset(to.AddDays(1).AddTicks(-1),TimeZoneInfo.Local.GetUtcOffset(to)).ToUnixTimeMilliseconds()})??new();
        NotificationsGrid.ItemsSource=await client.CallAsync<List<NotificationDto>>("calendar.notifications",new JsonObject{["unreadOnly"]=true})??new();
    }
    private async void OnRefreshCalendar(object s,RoutedEventArgs e){try{using var c=await ConnectAsync();await LoadCalendarAsync(c);BusinessFeedback.Text="Agenda et notifications actualis\u00E9s.";}catch(Exception ex){BusinessFeedback.Text=ex.Message;}}
    private void OnNewCalendarReminder(object s,RoutedEventArgs e){_calendarRuleId=null;CalendarGrid.SelectedItem=null;CalendarTitle.Clear();CalendarDescription.Clear();CalendarStart.Text=DateTime.Today.ToString("yyyy-MM-dd");CalendarEnd.Clear();BusinessFeedback.Text="Nouveau rappel manuel.";}
    private void OnCalendarSelected(object s,SelectionChangedEventArgs e)
    {
        if(CalendarGrid.SelectedItem is not CalendarEventDto item)return;
        _calendarOccurrenceId=item.OccurrenceId;_calendarRuleId=item.SourceType is null?item.RuleId:null;_calendarNotificationId=item.NotificationId;
        CalendarTitle.Text=item.Title;CalendarDescription.Text=item.Description??"";
        CalendarStart.Text=FormatDate(item.DueAtUtc);CalendarEnd.Clear();
    }
    private void OnNotificationSelected(object s,SelectionChangedEventArgs e)
    {if(NotificationsGrid.SelectedItem is NotificationDto item){_calendarNotificationId=item.Id;_calendarOccurrenceId=item.OccurrenceId;}}
    private async void OnSaveCalendarReminder(object s,RoutedEventArgs e)
    {
        if(string.IsNullOrWhiteSpace(CalendarTitle.Text)||!TryDate(CalendarStart.Text,out var start)||!start.HasValue||!TryDate(CalendarEnd.Text,out var end)){BusinessFeedback.Text="Titre ou dates invalides.";return;}
        if(end.HasValue&&end.Value<start.Value){BusinessFeedback.Text="La fin doit suivre le d\u00E9but.";return;}
        try{using var c=await ConnectAsync();var args=new JsonObject{["title"]=CalendarTitle.Text.Trim(),["description"]=NullIfEmpty(CalendarDescription.Text),["startAtUtc"]=start.Value,["endAtUtc"]=end.HasValue?JsonValue.Create(end.Value):null};
            if(_calendarRuleId is null){var item=await c.CallAsync<CalendarReminderDto>("calendar.rule.create",args);_calendarRuleId=item?.Id;}
            else{args["id"]=_calendarRuleId;await c.CallAsync<CalendarReminderDto>("calendar.rule.update",args);}
            await LoadCalendarAsync(c);BusinessFeedback.Text="Rappel enregistr\u00E9 et notification cr\u00E9\u00E9e.";
        }catch(Exception ex){BusinessFeedback.Text="Enregistrement du rappel impossible : "+ex.Message;}
    }
    private async void OnArchiveCalendarReminder(object s,RoutedEventArgs e)
    {
        if(_calendarRuleId is null){BusinessFeedback.Text="S\u00E9lectionnez un rappel manuel.";return;}
        try{using var c=await ConnectAsync();await c.CallAsync<object>("calendar.rule.archive",new JsonObject{["id"]=_calendarRuleId});OnNewCalendarReminder(s,e);await LoadCalendarAsync(c);BusinessFeedback.Text="Rappel archiv\u00E9.";}
        catch(Exception ex){BusinessFeedback.Text=ex.Message;}
    }
    private async void OnCompleteCalendar(object s,RoutedEventArgs e)
    {
        if(_calendarOccurrenceId is null){BusinessFeedback.Text="S\u00E9lectionnez une \u00E9ch\u00E9ance.";return;}
        try{using var c=await ConnectAsync();await c.CallAsync<object>("calendar.occurrence.complete",new JsonObject{["id"]=_calendarOccurrenceId});await LoadCalendarAsync(c);BusinessFeedback.Text="\u00C9ch\u00E9ance termin\u00E9e.";}
        catch(Exception ex){BusinessFeedback.Text=ex.Message;}
    }
    private async void OnSnoozeCalendar(object s,RoutedEventArgs e)
    {
        if(_calendarOccurrenceId is null){BusinessFeedback.Text="S\u00E9lectionnez une \u00E9ch\u00E9ance.";return;}
        try{using var c=await ConnectAsync();await c.CallAsync<object>("calendar.occurrence.snooze",new JsonObject{["id"]=_calendarOccurrenceId,["untilUtc"]=DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeMilliseconds()});await LoadCalendarAsync(c);BusinessFeedback.Text="\u00C9ch\u00E9ance report\u00E9e de 24 heures.";}
        catch(Exception ex){BusinessFeedback.Text=ex.Message;}
    }
    private async void OnDismissCalendar(object s,RoutedEventArgs e)
    {
        if(_calendarOccurrenceId is null){BusinessFeedback.Text="Sélectionnez une échéance.";return;}
        try{using var c=await ConnectAsync();await c.CallAsync<object>("calendar.occurrence.dismiss",new JsonObject{["id"]=_calendarOccurrenceId});await LoadCalendarAsync(c);BusinessFeedback.Text="Échéance ignorée.";}
        catch(Exception ex){BusinessFeedback.Text=ex.Message;}
    }
    private async void OnMarkNotificationRead(object s,RoutedEventArgs e)
    {
        if(_calendarNotificationId is null){BusinessFeedback.Text="S\u00E9lectionnez une notification.";return;}
        try{using var c=await ConnectAsync();await c.CallAsync<object>("calendar.notification.read",new JsonObject{["id"]=_calendarNotificationId});await LoadCalendarAsync(c);BusinessFeedback.Text="Notification marqu\u00E9e comme lue.";}
        catch(Exception ex){BusinessFeedback.Text=ex.Message;}
    }

    private async Task LoadTasksAsync(IpcClient client)
    {
        TasksGrid.ItemsSource = await client.CallAsync<List<TaskDto>>("task.list", new JsonObject
        {
            ["includeArchived"] = TaskShowArchived.IsChecked == true
        }) ?? new();
    }

    private async void OnReloadTasks(object s, RoutedEventArgs e)
    {
        try { using var c = await ConnectAsync(); await LoadTasksAsync(c); }
        catch (Exception ex) { BusinessFeedback.Text = ex.Message; }
    }

    private async void OnTaskFilterChanged(object s, RoutedEventArgs e)
    {
        try { using var c = await ConnectAsync(); await LoadTasksAsync(c); }
        catch (Exception ex) { BusinessFeedback.Text = ex.Message; }
    }

    private void OnNewTask(object s, RoutedEventArgs e)
    {
        _taskId = null;
        TasksGrid.SelectedItem = null;
        TaskTitle.Clear();
        TaskDescription.Clear();
        TaskDue.Clear();
        TaskPriority.SelectedIndex = 0;
        TaskCategory.Clear();
        TaskReminderId.Clear();
        BusinessFeedback.Text = "Nouvelle tâche.";
    }

    private void OnTaskSelected(object s, SelectionChangedEventArgs e)
    {
        if (TasksGrid.SelectedItem is not TaskDto item) return;
        _taskId = item.Id;
        TaskTitle.Text = item.Title;
        TaskDescription.Text = item.Description ?? "";
        TaskDue.Text = item.DueAtUtc.HasValue
            ? DateTimeOffset.FromUnixTimeMilliseconds(item.DueAtUtc.Value).ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
            : "";
        SelectTag(TaskPriority, item.Priority);
        TaskCategory.Text = item.Category ?? "";
        TaskReminderId.Text = item.ReminderId ?? "";
    }

    private JsonObject BuildTaskArgs()
    {
        long? due = null;
        if (!string.IsNullOrWhiteSpace(TaskDue.Text))
        {
            if (!DateTime.TryParseExact(TaskDue.Text.Trim(), "yyyy-MM-dd HH:mm",
                    CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var localDue))
                throw new ArgumentException("Échéance invalide. Format attendu : AAAA-MM-JJ HH:mm.");
            due = new DateTimeOffset(localDue).ToUnixTimeMilliseconds();
        }
        return new JsonObject
        {
            ["title"] = TaskTitle.Text.Trim(),
            ["description"] = NullIfEmpty(TaskDescription.Text),
            ["dueAtUtc"] = due.HasValue ? JsonValue.Create(due.Value) : null,
            ["priority"] = SelectedTag(TaskPriority, "normal"),
            ["category"] = NullIfEmpty(TaskCategory.Text),
            ["reminderId"] = NullIfEmpty(TaskReminderId.Text)
        };
    }

    private async void OnSaveTask(object s, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(TaskTitle.Text))
        {
            BusinessFeedback.Text = "Le titre de la tâche est obligatoire.";
            return;
        }
        try
        {
            using var c = await ConnectAsync();
            var args = BuildTaskArgs();
            if (_taskId is null)
            {
                var created = await c.CallAsync<TaskDto>("task.create", args);
                _taskId = created?.Id;
            }
            else
            {
                args["id"] = _taskId;
                await c.CallAsync<TaskDto>("task.update", args);
            }
            await LoadTasksAsync(c);
            BusinessFeedback.Text = "Tâche enregistrée.";
        }
        catch (Exception ex) { BusinessFeedback.Text = "Enregistrement impossible : " + ex.Message; }
    }

    private async void OnCompleteTask(object s, RoutedEventArgs e)
    {
        if (_taskId is null) { BusinessFeedback.Text = "Sélectionnez une tâche."; return; }
        try
        {
            using var c = await ConnectAsync();
            await c.CallAsync<object>("task.complete", new JsonObject { ["id"] = _taskId });
            await LoadTasksAsync(c);
            BusinessFeedback.Text = "Tâche terminée.";
        }
        catch (Exception ex) { BusinessFeedback.Text = ex.Message; }
    }

    private async void OnArchiveTask(object s, RoutedEventArgs e)
    {
        if (_taskId is null) { BusinessFeedback.Text = "Sélectionnez une tâche."; return; }
        try
        {
            using var c = await ConnectAsync();
            await c.CallAsync<object>("task.archive", new JsonObject { ["id"] = _taskId });
            await LoadTasksAsync(c);
            BusinessFeedback.Text = "Tâche archivée.";
        }
        catch (Exception ex) { BusinessFeedback.Text = ex.Message; }
    }

    private async void OnRestoreTask(object s, RoutedEventArgs e)
    {
        if (_taskId is null) { BusinessFeedback.Text = "Sélectionnez une tâche archivée."; return; }
        try
        {
            using var c = await ConnectAsync();
            await c.CallAsync<object>("task.restore", new JsonObject { ["id"] = _taskId });
            await LoadTasksAsync(c);
            BusinessFeedback.Text = "Tâche restaurée.";
        }
        catch (Exception ex) { BusinessFeedback.Text = ex.Message; }
    }

    private async void OnDeleteTask(object s, RoutedEventArgs e)
    {
        if (_taskId is null) { BusinessFeedback.Text = "Sélectionnez une tâche."; return; }
        if (MessageBox.Show("Supprimer cette tâche ? Elle restera récupérable.", "IDEAL",
                MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        try
        {
            using var c = await ConnectAsync();
            await c.CallAsync<object>("task.delete", new JsonObject { ["id"] = _taskId });
            _taskId = null;
            await LoadTasksAsync(c);
            BusinessFeedback.Text = "Tâche supprimée.";
        }
        catch (Exception ex) { BusinessFeedback.Text = ex.Message; }
    }

    private async Task LoadFleetAsync(IpcClient client)
    {
        FleetGrid.ItemsSource=await client.CallAsync<List<FleetAssetDto>>("fleet.list",new JsonObject{["type"]=SelectedTag(FleetTypeFilter,""),["search"]=FleetSearch.Text.Trim()})??new();
    }
    private async Task LoadFleetDetailsAsync(IpcClient client,string id,string type)
    {
        FleetExpensesGrid.ItemsSource=await client.CallAsync<List<AssetExpenseDto>>("fleet.expense.list",new JsonObject{["assetId"]=id})??new();
        FleetAttachments.ItemsSource=await client.CallAsync<List<EntityAttachmentDto>>("entity.attachment.list",new JsonObject{["entityType"]=type,["entityId"]=id})??new();
    }
    private async void OnSearchFleet(object s,RoutedEventArgs e){try{using var c=await ConnectAsync();await LoadFleetAsync(c);}catch(Exception ex){BusinessFeedback.Text=ex.Message;}}
    private void OnNewFleet(object s,RoutedEventArgs e)
    {
        _fleetId=null;_fleetType=null;FleetGrid.SelectedItem=null;
        foreach(var box in new[]{FleetName,FleetRegistration,FleetSerial,FleetMake,FleetModel,FleetOwner,FleetEmployee,FleetProject,FleetMaintenance,FleetInsurance,FleetInspection,FleetPurchaseDate,FleetPurchaseValue,FleetNotes,FleetExpenseAmount,FleetExpenseCategory})box.Clear();
        FleetType.SelectedIndex=0;FleetOwnership.SelectedIndex=0;FleetStatus.SelectedIndex=0;FleetExpensesGrid.ItemsSource=null;FleetAttachments.ItemsSource=null;
        BusinessFeedback.Text="Nouvel actif.";
    }
    private async void OnFleetSelected(object s,SelectionChangedEventArgs e)
    {
        if(FleetGrid.SelectedItem is not FleetAssetDto item)return;
        _fleetId=item.Id;_fleetType=item.AssetType;SelectTag(FleetType,item.AssetType);FleetName.Text=item.Name;FleetRegistration.Text=item.Registration??"";
        FleetSerial.Text=item.SerialNumber??"";FleetMake.Text=item.Make??"";FleetModel.Text=item.Model??"";SelectTag(FleetOwnership,item.OwnershipType);
        FleetOwner.Text=item.OwnerName??"";FleetEmployee.Text=item.AssignedEmployeeId??"";FleetProject.Text=item.ProjectId??"";SelectTag(FleetStatus,item.Status);
        FleetMaintenance.Text=FormatDate(item.MaintenanceDueUtc);FleetInsurance.Text=FormatDate(item.InsuranceExpiryUtc);FleetInspection.Text=FormatDate(item.InspectionExpiryUtc);
        FleetPurchaseDate.Text=FormatDate(item.PurchaseDateUtc);FleetPurchaseValue.Text=item.PurchaseValue?.ToString(CultureInfo.InvariantCulture)??"";FleetNotes.Text=item.Notes??"";
        try{using var c=await ConnectAsync();await LoadFleetDetailsAsync(c,item.Id,item.AssetType);}catch(Exception ex){BusinessFeedback.Text=ex.Message;}
    }
    private JsonObject BuildFleetArgs()
    {
        if(!TryDate(FleetMaintenance.Text,out var maintenance)||!TryDate(FleetInsurance.Text,out var insurance)||!TryDate(FleetInspection.Text,out var inspection)||!TryDate(FleetPurchaseDate.Text,out var purchaseDate))
            throw new ArgumentException("Date invalide. Format AAAA-MM-JJ.");
        decimal? value=null;if(!string.IsNullOrWhiteSpace(FleetPurchaseValue.Text)){if(!decimal.TryParse(FleetPurchaseValue.Text,NumberStyles.Number,CultureInfo.InvariantCulture,out var parsed)||parsed<0)throw new ArgumentException("Valeur d'achat invalide.");value=parsed;}
        return new JsonObject{["type"]=SelectedTag(FleetType,"vehicle"),["name"]=FleetName.Text.Trim(),["registration"]=NullIfEmpty(FleetRegistration.Text),["serialNumber"]=NullIfEmpty(FleetSerial.Text),
            ["make"]=NullIfEmpty(FleetMake.Text),["model"]=NullIfEmpty(FleetModel.Text),["ownershipType"]=SelectedTag(FleetOwnership,"company"),["ownerName"]=NullIfEmpty(FleetOwner.Text),
            ["assignedEmployeeId"]=NullIfEmpty(FleetEmployee.Text),["projectId"]=NullIfEmpty(FleetProject.Text),["status"]=SelectedTag(FleetStatus,"available"),
            ["maintenanceDueUtc"]=maintenance.HasValue?JsonValue.Create(maintenance.Value):null,["insuranceExpiryUtc"]=insurance.HasValue?JsonValue.Create(insurance.Value):null,
            ["inspectionExpiryUtc"]=inspection.HasValue?JsonValue.Create(inspection.Value):null,["purchaseDateUtc"]=purchaseDate.HasValue?JsonValue.Create(purchaseDate.Value):null,
            ["purchaseValue"]=value.HasValue?JsonValue.Create(value.Value):null,["notes"]=NullIfEmpty(FleetNotes.Text)};
    }
    private async void OnSaveFleet(object s,RoutedEventArgs e)
    {
        if(string.IsNullOrWhiteSpace(FleetName.Text)){BusinessFeedback.Text="Le nom est obligatoire.";return;}
        try{var args=BuildFleetArgs();using var c=await ConnectAsync();if(_fleetId is null){var item=await c.CallAsync<FleetAssetDto>("fleet.create",args);_fleetId=item?.Id;_fleetType=item?.AssetType;}
            else{args["id"]=_fleetId;await c.CallAsync<FleetAssetDto>("fleet.update",args);}
            await LoadFleetAsync(c);BusinessFeedback.Text="Actif enregistr\u00E9.";
        }catch(Exception ex){BusinessFeedback.Text="Enregistrement impossible : "+ex.Message;}
    }
    private async void OnArchiveFleet(object s,RoutedEventArgs e)
    {
        if(_fleetId is null){BusinessFeedback.Text="S\u00E9lectionnez un actif.";return;}
        if(MessageBox.Show("Archiver cet actif ?","Confirmation",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)return;
        try{using var c=await ConnectAsync();await c.CallAsync<object>("fleet.archive",new JsonObject{["id"]=_fleetId});OnNewFleet(s,e);await LoadFleetAsync(c);BusinessFeedback.Text="Actif archiv\u00E9.";}
        catch(Exception ex){BusinessFeedback.Text=ex.Message;}
    }
    private async void OnAddFleetExpense(object s,RoutedEventArgs e)
    {
        if(_fleetId is null){BusinessFeedback.Text="Enregistrez d'abord l'actif.";return;}
        if(!decimal.TryParse(FleetExpenseAmount.Text,NumberStyles.Number,CultureInfo.InvariantCulture,out var amount)||amount<=0){BusinessFeedback.Text="Montant invalide.";return;}
        try{using var c=await ConnectAsync();await c.CallAsync<AssetExpenseDto>("fleet.expense.add",new JsonObject{["assetId"]=_fleetId,["amount"]=amount,["expenseDateUtc"]=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),["category"]=FleetExpenseCategory.Text.Trim()});
            FleetExpensesGrid.ItemsSource=await c.CallAsync<List<AssetExpenseDto>>("fleet.expense.list",new JsonObject{["assetId"]=_fleetId})??new();BusinessFeedback.Text="D\u00E9pense enregistr\u00E9e.";
        }catch(Exception ex){BusinessFeedback.Text=ex.Message;}
    }
    private async void OnAddFleetAttachment(object s,RoutedEventArgs e){if(_fleetId is null||_fleetType is null){BusinessFeedback.Text="Enregistrez d'abord l'actif.";return;}await AddAttachmentAsync(_fleetType,_fleetId,FleetAttachments);}
    private async void OnOpenFleetAttachment(object s,RoutedEventArgs e){if(_fleetId is not null&&_fleetType is not null)await OpenAttachmentAsync(_fleetType,_fleetId,FleetAttachments);}
    private async void OnDownloadFleetAttachment(object s,RoutedEventArgs e){if(_fleetId is not null&&_fleetType is not null)await DownloadAttachmentAsync(_fleetType,_fleetId,FleetAttachments);}
    private async void OnDeleteFleetAttachment(object s,RoutedEventArgs e){if(_fleetId is not null&&_fleetType is not null)await DeleteAttachmentAsync(_fleetType,_fleetId,FleetAttachments);}

    private async Task LoadFinanceAsync(IpcClient client)
    {
        FinanceGrid.ItemsSource=await client.CallAsync<List<FinancialInvoiceDto>>("finance.list",new JsonObject
        {["search"]=FinanceSearch.Text.Trim(),["type"]=SelectedTag(FinanceTypeFilter,""),["status"]=SelectedTag(FinanceStatusFilter,"")})??new();
    }
    private async Task LoadFinanceTaxAsync(IpcClient client)
    {
        var setting=await client.CallAsync<JsonObject>("finance.tax.get");
        FinanceDefaultTva.Text=setting?["rate"]?.ToString()??"19";
    }
    private async Task LoadFinanceDetailsAsync(IpcClient client,string id)
    {
        FinanceLinesGrid.ItemsSource=await client.CallAsync<List<InvoiceLineDto>>("finance.line.list",new JsonObject{["invoiceId"]=id})??new();
        FinancePaymentsGrid.ItemsSource=await client.CallAsync<List<InvoicePaymentDto>>("finance.payment.list",new JsonObject{["invoiceId"]=id})??new();
    }
    private async void OnSearchFinance(object s,RoutedEventArgs e)
    {try{using var c=await ConnectAsync();await LoadFinanceAsync(c);}catch(Exception ex){BusinessFeedback.Text=ex.Message;}}
    private void OnNewFinance(object s,RoutedEventArgs e)
    {
        _financeId=null;FinanceGrid.SelectedItem=null;
        foreach(var box in new[]{FinanceNumber,FinanceClient,FinanceContract,FinanceProject,FinanceHt,FinanceIssued,FinanceDue,FinanceNotes,FinancePaymentAmount,FinancePaymentMethod,FinanceLineDescription,FinanceLinePrice})box.Clear();
        FinanceLineQuantity.Text="1";FinanceCurrency.Text="DZD";FinanceType.SelectedIndex=0;FinanceLinesGrid.ItemsSource=null;FinancePaymentsGrid.ItemsSource=null;
        BusinessFeedback.Text="Nouveau document financier.";
    }
    private async void OnFinanceSelected(object s,SelectionChangedEventArgs e)
    {
        if(FinanceGrid.SelectedItem is not FinancialInvoiceDto item)return;
        _financeId=item.Id;FinanceNumber.Text=item.InvoiceNumber??"";FinanceClient.Text=item.ClientId??"";FinanceContract.Text=item.ContractId??"";
        FinanceProject.Text=item.ProjectId??"";FinanceHt.Text=item.HtAmount.ToString(CultureInfo.InvariantCulture);FinanceTvaRate.Text=item.TvaRate.ToString(CultureInfo.InvariantCulture);
        FinanceCurrency.Text=item.Currency;FinanceIssued.Text=FormatDate(item.IssuedAtUtc);FinanceDue.Text=FormatDate(item.DueAtUtc);FinanceNotes.Text=item.Notes??"";
        SelectTag(FinanceType,item.InvoiceType);
        try{using var c=await ConnectAsync();await LoadFinanceDetailsAsync(c,item.Id);}catch(Exception ex){BusinessFeedback.Text=ex.Message;}
    }
    private JsonObject BuildFinanceArgs()
    {
        if(!decimal.TryParse(FinanceHt.Text,NumberStyles.Number,CultureInfo.InvariantCulture,out var ht)||ht<0)throw new ArgumentException("Montant HT invalide.");
        if(!decimal.TryParse(FinanceTvaRate.Text,NumberStyles.Number,CultureInfo.InvariantCulture,out var rate)||rate<0||rate>100)throw new ArgumentException("Taux TVA invalide (0 \u00E0 100).");
        if(!TryDate(FinanceIssued.Text,out var issued)||!TryDate(FinanceDue.Text,out var due))throw new ArgumentException("Dates invalides. Format AAAA-MM-JJ.");
        if(issued.HasValue&&due.HasValue&&due.Value<issued.Value)throw new ArgumentException("L'\u00E9ch\u00E9ance pr\u00E9c\u00E8de la date d'\u00E9mission.");
        return new JsonObject{["type"]=SelectedTag(FinanceType,"invoice"),["clientId"]=FinanceClient.Text.Trim(),["contractId"]=NullIfEmpty(FinanceContract.Text),["projectId"]=NullIfEmpty(FinanceProject.Text),
            ["htAmount"]=JsonValue.Create(ht),["tvaRate"]=JsonValue.Create(rate),["currency"]=NullIfEmpty(FinanceCurrency.Text)??"DZD",
            ["issuedAtUtc"]=issued.HasValue?JsonValue.Create(issued.Value):null,["dueAtUtc"]=due.HasValue?JsonValue.Create(due.Value):null,["notes"]=NullIfEmpty(FinanceNotes.Text)};
    }
    private async void OnSaveFinance(object s,RoutedEventArgs e)
    {
        try
        {
            var args=BuildFinanceArgs();using var c=await ConnectAsync();
            if(_financeId is null){var created=await c.CallAsync<FinancialInvoiceDto>("finance.create",args);_financeId=created?.Id;FinanceNumber.Text=created?.InvoiceNumber??"";}
            else{args["id"]=_financeId;await c.CallAsync<FinancialInvoiceDto>("finance.update",args);}
            await LoadFinanceAsync(c);if(_financeId is not null)await LoadFinanceDetailsAsync(c,_financeId);
            BusinessFeedback.Text="Document financier enregistr\u00E9.";
        }catch(Exception ex){BusinessFeedback.Text="Enregistrement impossible : "+ex.Message;}
    }
    private async void OnIssueFinance(object s,RoutedEventArgs e)
    {
        if(_financeId is null){BusinessFeedback.Text="Enregistrez d'abord le document.";return;}
        try{using var c=await ConnectAsync();await c.CallAsync<object>("finance.issue",new JsonObject{["id"]=_financeId});await LoadFinanceAsync(c);BusinessFeedback.Text="Document \u00E9mis."; }
        catch(Exception ex){BusinessFeedback.Text="\u00C9mission impossible : "+ex.Message;}
    }
    private async void OnAddFinanceLine(object s,RoutedEventArgs e)
    {
        if(_financeId is null){BusinessFeedback.Text="Enregistrez d'abord le devis ou la facture.";return;}
        if(!decimal.TryParse(FinanceLineQuantity.Text,NumberStyles.Number,CultureInfo.InvariantCulture,out var qty)||!decimal.TryParse(FinanceLinePrice.Text,NumberStyles.Number,CultureInfo.InvariantCulture,out var price)){BusinessFeedback.Text="Quantit\u00E9 ou prix invalide.";return;}
        try{using var c=await ConnectAsync();await c.CallAsync<InvoiceLineDto>("finance.line.add",new JsonObject{["invoiceId"]=_financeId,["description"]=FinanceLineDescription.Text.Trim(),["quantity"]=qty,["unitPriceHt"]=price});
            await LoadFinanceDetailsAsync(c,_financeId);var fresh=await c.CallAsync<List<FinancialInvoiceDto>>("finance.list",new JsonObject{["search"]=FinanceNumber.Text});
            var item=fresh?.FirstOrDefault(x=>x.Id==_financeId);if(item is not null)FinanceHt.Text=item.HtAmount.ToString(CultureInfo.InvariantCulture);
            BusinessFeedback.Text="Ligne ajout\u00E9e et totaux recalcul\u00E9s.";
        }catch(Exception ex){BusinessFeedback.Text="Ajout de ligne impossible : "+ex.Message;}
    }
    private async void OnAddFinancePayment(object s,RoutedEventArgs e)
    {
        if(_financeId is null){BusinessFeedback.Text="S\u00E9lectionnez une facture.";return;}
        if(!decimal.TryParse(FinancePaymentAmount.Text,NumberStyles.Number,CultureInfo.InvariantCulture,out var amount)||amount<=0){BusinessFeedback.Text="Montant du paiement invalide.";return;}
        try{using var c=await ConnectAsync();await c.CallAsync<InvoicePaymentDto>("finance.payment.add",new JsonObject{["invoiceId"]=_financeId,["amount"]=amount,["paidAtUtc"]=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),["method"]=NullIfEmpty(FinancePaymentMethod.Text)});
            await LoadFinanceAsync(c);await LoadFinanceDetailsAsync(c,_financeId);FinancePaymentAmount.Clear();BusinessFeedback.Text="Paiement enregistr\u00E9.";
        }catch(Exception ex){BusinessFeedback.Text="Paiement refus\u00E9 : "+ex.Message;}
    }
    private async void OnSaveFinanceTax(object s,RoutedEventArgs e)
    {
        if(!decimal.TryParse(FinanceDefaultTva.Text,NumberStyles.Number,CultureInfo.InvariantCulture,out var rate)){BusinessFeedback.Text="Taux TVA invalide.";return;}
        try{using var c=await ConnectAsync();var result=await c.CallAsync<JsonObject>("finance.tax.set",new JsonObject{["rate"]=rate});FinanceTvaRate.Text=result?["rate"]?.ToString()??FinanceDefaultTva.Text;BusinessFeedback.Text="Taux TVA local enregistr\u00E9.";}
        catch(Exception ex){BusinessFeedback.Text="Param\u00E8tre fiscal non enregistr\u00E9 : "+ex.Message;}
    }
    private async void OnArchiveFinance(object s,RoutedEventArgs e)
    {
        if(_financeId is null){BusinessFeedback.Text="S\u00E9lectionnez un document.";return;}
        if(MessageBox.Show("Archiver ce document financier ?","Confirmation",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)return;
        try{using var c=await ConnectAsync();await c.CallAsync<object>("finance.archive",new JsonObject{["id"]=_financeId});OnNewFinance(s,e);await LoadFinanceAsync(c);BusinessFeedback.Text="Document archiv\u00E9.";}
        catch(Exception ex){BusinessFeedback.Text=ex.Message;}
    }
    private async void OnPreviewFinance(object s,RoutedEventArgs e)
    {
        if(FinanceGrid.SelectedItem is not FinancialInvoiceDto item){BusinessFeedback.Text="S\u00E9lectionnez ou enregistrez un document financier.";return;}
        var doc=new FlowDocument{PagePadding=new Thickness(55),FontFamily=new FontFamily("Arial"),FontSize=12};
        doc.Blocks.Add(new Paragraph(new Run(item.InvoiceType=="quotation"?"DEVIS":"FACTURE")){FontSize=24,FontWeight=FontWeights.Bold,TextAlignment=TextAlignment.Center,Margin=new Thickness(0,0,0,24)});
        void Add(string label,string value)=>doc.Blocks.Add(new Paragraph(new Run(label+" : "+value)){Margin=new Thickness(0,3,0,3)});
        Add("Num\u00E9ro",item.InvoiceNumber??"");Add("Client (ID)",item.ClientId??"");Add("Contrat / Projet",(item.ContractId??"—")+" / "+(item.ProjectId??"—"));
        Add("Date d'\u00E9mission",FormatDate(item.IssuedAtUtc));Add("\u00C9ch\u00E9ance",FormatDate(item.DueAtUtc));Add("Total HT",item.HtAmount.ToString("N2",CultureInfo.GetCultureInfo("fr-FR"))+" "+item.Currency);
        Add("TVA ("+item.TvaRate.ToString(CultureInfo.InvariantCulture)+" %)",item.TvaAmount.ToString("N2",CultureInfo.GetCultureInfo("fr-FR"))+" "+item.Currency);
        Add("TOTAL TTC",item.TtcAmount.ToString("N2",CultureInfo.GetCultureInfo("fr-FR"))+" "+item.Currency);Add("D\u00E9j\u00E0 pay\u00E9",item.PaidAmount.ToString("N2",CultureInfo.GetCultureInfo("fr-FR"))+" "+item.Currency);
        Add("Solde restant",item.OutstandingAmount.ToString("N2",CultureInfo.GetCultureInfo("fr-FR"))+" "+item.Currency);
        doc.Blocks.Add(new Paragraph(new Run("Notes : "+(item.Notes??"—"))){Margin=new Thickness(0,18,0,4)});
        var viewer=new FlowDocumentScrollViewer{Document=doc,IsToolBarVisible=true};
        new Window{Title="Aper\u00E7u — "+item.InvoiceNumber,Width=850,Height=900,Owner=this,Content=viewer,Background=Brushes.White}.ShowDialog();
        if(MessageBox.Show("Choisissez « Microsoft Print to PDF » pour exporter un PDF, ou une imprimante pour imprimer.","PDF / Impression",MessageBoxButton.YesNo,MessageBoxImage.Question)==MessageBoxResult.Yes)
        {var dialog=new PrintDialog();if(dialog.ShowDialog()==true)dialog.PrintDocument(((IDocumentPaginatorSource)doc).DocumentPaginator,item.InvoiceNumber??"Document financier");}
    }

    private async Task LoadContractsAsync(IpcClient client)
    {
        ContractGrid.ItemsSource = await client.CallAsync<List<ContractDto>>("contract.list", new JsonObject
        {
            ["search"]=ContractSearch.Text.Trim(), ["status"]=SelectedTag(ContractFilter,""),
            ["sortBy"]="created", ["descending"]=true
        }) ?? new();
    }
    private async Task RefreshContractsAsync()
    {
        try { using var c=await ConnectAsync(); await LoadContractsAsync(c); BusinessFeedback.Text="Liste des contrats actualis\u00E9e."; }
        catch(Exception ex){BusinessFeedback.Text="Chargement des contrats impossible : "+ex.Message;}
    }
    private async void OnRefreshContracts(object s,RoutedEventArgs e)=>await RefreshContractsAsync();
    private async void OnSearchContracts(object s,RoutedEventArgs e)=>await RefreshContractsAsync();
    private void OnNewContract(object s,RoutedEventArgs e)
    {
        _contractId=null;ContractGrid.SelectedItem=null;
        foreach(var box in new[]{ContractNumber,ContractTitle,ContractClient,ContractProject,ContractSite,ContractStart,ContractEnd,ContractAmount,ContractCurrency,ContractNotes})box.Clear();
        ContractCurrency.Text="DZD";ContractStatus.SelectedIndex=0;ContractAttachments.ItemsSource=null;
        BusinessFeedback.Text="Nouveau contrat.";
    }
    private async void OnContractSelected(object s,SelectionChangedEventArgs e)
    {
        if(ContractGrid.SelectedItem is not ContractDto item)return;
        _contractId=item.Id;ContractNumber.Text=item.ContractNumber??"";ContractTitle.Text=item.Title;
        ContractClient.Text=item.ClientId??"";ContractProject.Text=item.ProjectId??"";ContractSite.Text=item.SiteId??"";
        ContractStart.Text=FormatDate(item.StartDateUtc);ContractEnd.Text=FormatDate(item.EndDateUtc);
        ContractAmount.Text=item.Amount?.ToString(CultureInfo.InvariantCulture)??"";ContractCurrency.Text=item.Currency??"DZD";
        SelectTag(ContractStatus,item.Status);ContractNotes.Text=item.Notes??"";
        await LoadAttachmentsAsync("contract",item.Id,ContractAttachments);
    }
    private JsonObject BuildContractArgs()
    {
        if(!TryDate(ContractStart.Text,out var start)||!TryDate(ContractEnd.Text,out var end))throw new ArgumentException("Dates invalides. Utilisez AAAA-MM-JJ.");
        if(!TryNullableDouble(ContractAmount.Text,out var amount))throw new ArgumentException("Montant invalide.");
        return new JsonObject
        {
            ["contractNumber"]=NullIfEmpty(ContractNumber.Text),["title"]=ContractTitle.Text.Trim(),
            ["clientId"]=NullIfEmpty(ContractClient.Text),["projectId"]=NullIfEmpty(ContractProject.Text),["siteId"]=NullIfEmpty(ContractSite.Text),
            ["status"]=SelectedTag(ContractStatus,"draft"),["amount"]=amount.HasValue?JsonValue.Create(amount.Value):null,
            ["currency"]=NullIfEmpty(ContractCurrency.Text)??"DZD",
            ["startDateUtc"]=start.HasValue?JsonValue.Create(start.Value):null,["endDateUtc"]=end.HasValue?JsonValue.Create(end.Value):null,
            ["notes"]=NullIfEmpty(ContractNotes.Text)
        };
    }
    private async void OnSaveContract(object s,RoutedEventArgs e)
    {
        if(string.IsNullOrWhiteSpace(ContractTitle.Text)){BusinessFeedback.Text="L'intitul\u00E9 du contrat est obligatoire.";return;}
        try
        {
            var args=BuildContractArgs();using var c=await ConnectAsync();
            if(_contractId is null)
            {
                var created=await c.CallAsync<ContractDto>("contract.create",args);
                _contractId=created?.Id;ContractNumber.Text=created?.ContractNumber??ContractNumber.Text;
            }
            else{args["id"]=_contractId;await c.CallAsync<ContractDto>("contract.update",args);}
            await LoadContractsAsync(c);BusinessFeedback.Text="Contrat enregistr\u00E9.";
        }
        catch(Exception ex){BusinessFeedback.Text="Enregistrement impossible : "+ex.Message;}
    }
    private async void OnArchiveContract(object s,RoutedEventArgs e)
    {
        if(_contractId is null){BusinessFeedback.Text="S\u00E9lectionnez un contrat.";return;}
        if(MessageBox.Show("Archiver ce contrat ?","Confirmation",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)return;
        try{using var c=await ConnectAsync();await c.CallAsync<object>("contract.archive",new JsonObject{["id"]=_contractId});OnNewContract(s,e);await LoadContractsAsync(c);BusinessFeedback.Text="Contrat archiv\u00E9.";}
        catch(Exception ex){BusinessFeedback.Text=ex.Message;}
    }
    private FlowDocument BuildContractDocument(ContractDto item)
    {
        var doc=new FlowDocument{PagePadding=new Thickness(55),FontFamily=new FontFamily("Arial"),FontSize=12};
        doc.Blocks.Add(new Paragraph(new Run("IDEAL — CONTRAT")){FontSize=22,FontWeight=FontWeights.Bold,TextAlignment=TextAlignment.Center,Margin=new Thickness(0,0,0,24)});
        void Add(string label,string? value){doc.Blocks.Add(new Paragraph(new Run(label+" : "+(string.IsNullOrWhiteSpace(value)?"—":value))){Margin=new Thickness(0,3,0,3)});}
        Add("Num\u00E9ro",item.ContractNumber);Add("Objet",item.Title);Add("Client (ID)",item.ClientId);Add("Projet (ID)",item.ProjectId);Add("Chantier (ID)",item.SiteId);
        Add("Date de d\u00E9but",FormatDate(item.StartDateUtc));Add("Date de fin",FormatDate(item.EndDateUtc));Add("Statut",item.Status);
        Add("Montant",item.Amount?.ToString("N2",CultureInfo.GetCultureInfo("fr-FR"))+" "+(item.Currency??"DZD"));
        doc.Blocks.Add(new Paragraph(new Run("Notes")){FontWeight=FontWeights.Bold,Margin=new Thickness(0,18,0,4)});
        doc.Blocks.Add(new Paragraph(new Run(item.Notes??"Aucune note.")){TextAlignment=TextAlignment.Justify});
        doc.Blocks.Add(new Paragraph(new Run("Document g\u00E9n\u00E9r\u00E9 par IDEAL. Les informations contractuelles doivent \u00EAtre v\u00E9rifi\u00E9es et compl\u00E9t\u00E9es par les parties avant signature.")){FontSize=9,Foreground=Brushes.Gray,Margin=new Thickness(0,24,0,0)});
        return doc;
    }
    private async void OnPreviewContract(object s,RoutedEventArgs e)
    {
        ContractDto? item=ContractGrid.SelectedItem as ContractDto;
        if(item is null)
        {
            if(_contractId is null){BusinessFeedback.Text="Enregistrez ou s\u00E9lectionnez un contrat.";return;}
            try{using var c=await ConnectAsync();item=await c.CallAsync<ContractDto>("contract.update",BuildContractArgsWithId(_contractId));}
            catch(Exception ex){BusinessFeedback.Text=ex.Message;return;}
        }
        if(item is null)return;
        var document=BuildContractDocument(item);
        var viewer=new FlowDocumentScrollViewer{Document=document,IsToolBarVisible=true,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        var preview=new Window{Title="Aper\u00E7u du contrat — "+item.ContractNumber,Width=850,Height=900,Owner=this,Content=viewer,Background=Brushes.White};
        preview.ShowDialog();
        var answer=MessageBox.Show("Ouvrir la fen\u00EAtre d'impression ? Choisissez « Microsoft Print to PDF » pour enregistrer un PDF.","Impression / PDF",MessageBoxButton.YesNo,MessageBoxImage.Question);
        if(answer==MessageBoxResult.Yes)
        {
            var dialog=new PrintDialog();
            if(dialog.ShowDialog()==true)dialog.PrintDocument(((IDocumentPaginatorSource)document).DocumentPaginator,"Contrat "+item.ContractNumber);
        }
    }
    private JsonObject BuildContractArgsWithId(string id){var a=BuildContractArgs();a["id"]=id;return a;}
    private async void OnAddContractAttachment(object s,RoutedEventArgs e){if(_contractId is null){BusinessFeedback.Text="Enregistrez d'abord le contrat.";return;}await AddAttachmentAsync("contract",_contractId,ContractAttachments);}
    private async void OnOpenContractAttachment(object s,RoutedEventArgs e){if(_contractId is not null)await OpenAttachmentAsync("contract",_contractId,ContractAttachments);}
    private async void OnDownloadContractAttachment(object s,RoutedEventArgs e){if(_contractId is not null)await DownloadAttachmentAsync("contract",_contractId,ContractAttachments);}
    private async void OnDeleteContractAttachment(object s,RoutedEventArgs e){if(_contractId is not null)await DeleteAttachmentAsync("contract",_contractId,ContractAttachments);}

    private async void OnRefreshEmployees(object sender, RoutedEventArgs e) => await RefreshEmployeesAsync();
    private async void OnSearchEmployees(object sender, RoutedEventArgs e) => await RefreshEmployeesAsync();
    private async Task RefreshEmployeesAsync()
    {
        try { using var c = await ConnectAsync(); await LoadEmployeesAsync(c); BusinessFeedback.Text = "Liste des employ\u00E9s actualis\u00E9e."; }
        catch (Exception ex) { BusinessFeedback.Text = ex.Message; }
    }

    private void OnNewEmployee(object sender, RoutedEventArgs e)
    {
        _employeeId = null; EmployeeGrid.SelectedItem = null;
        foreach (var box in new[] { EmpFirst, EmpLast, EmpJob, EmpEmail, EmpPhone, EmpAddress, EmpEmergencyName, EmpEmergencyPhone, EmpBank, EmpInsurance, EmpPhoto, EmpNotes }) box.Clear();
        EmpStatus.SelectedIndex = 0;
        BusinessFeedback.Text = "Nouvelle fiche employ\u00E9.";
    }

    private async void OnEmployeeSelected(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (EmployeeGrid.SelectedItem is not EmployeeDto x) return;
        _employeeId = x.Id; EmpFirst.Text=x.FirstName; EmpLast.Text=x.LastName; EmpJob.Text=x.JobTitle??"";
        EmpEmail.Text=x.Email??""; EmpPhone.Text=x.Phone??""; EmpAddress.Text=x.Address??"";
        EmpEmergencyName.Text=x.EmergencyName??""; EmpEmergencyPhone.Text=x.EmergencyPhone??"";
        EmpBank.Text=x.BankDetails??""; EmpInsurance.Text=x.InsuranceDetails??""; EmpPhoto.Text=x.PhotoBlobId??""; EmpNotes.Text=x.Notes??"";
        SelectTag(EmpStatus, x.Status);
        await LoadAttachmentsAsync("employee", x.Id, EmployeeAttachments);
    }

    private async void OnSaveEmployee(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(EmpFirst.Text) || string.IsNullOrWhiteSpace(EmpLast.Text))
        { BusinessFeedback.Text = "Le pr\u00E9nom et le nom sont obligatoires."; return; }
        try
        {
            using var c=await ConnectAsync();
            var args=new JsonObject { ["firstName"]=EmpFirst.Text.Trim(), ["lastName"]=EmpLast.Text.Trim(),
                ["jobTitle"]=NullIfEmpty(EmpJob.Text), ["email"]=NullIfEmpty(EmpEmail.Text), ["phone"]=NullIfEmpty(EmpPhone.Text),
                ["address"]=NullIfEmpty(EmpAddress.Text), ["emergencyName"]=NullIfEmpty(EmpEmergencyName.Text),
                ["emergencyPhone"]=NullIfEmpty(EmpEmergencyPhone.Text), ["bankDetails"]=NullIfEmpty(EmpBank.Text),
                ["insuranceDetails"]=NullIfEmpty(EmpInsurance.Text), ["photoBlobId"]=NullIfEmpty(EmpPhoto.Text),
                ["status"]=SelectedTag(EmpStatus,"active"), ["notes"]=NullIfEmpty(EmpNotes.Text) };
            if (_employeeId is null) await c.CallAsync<EmployeeDto>("employee.create",args);
            else { args["id"]=_employeeId; await c.CallAsync<EmployeeDto>("employee.update",args); }
            BusinessFeedback.Text="Fiche employ\u00E9 enregistr\u00E9e."; await LoadEmployeesAsync(c);
        }
        catch(Exception ex){BusinessFeedback.Text="Enregistrement impossible : "+ex.Message;}
    }

    private async void OnArchiveEmployee(object sender, RoutedEventArgs e)
    {
        if (_employeeId is null) { BusinessFeedback.Text="S\u00E9lectionnez un employ\u00E9."; return; }
        if(MessageBox.Show("Archiver cette fiche employ\u00E9 ?","Confirmation",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)return;
        try { using var c=await ConnectAsync(); await c.CallAsync<object>("employee.archive",new JsonObject{["id"]=_employeeId}); OnNewEmployee(sender,e); await LoadEmployeesAsync(c); BusinessFeedback.Text="Employ\u00E9 archiv\u00E9."; }
        catch(Exception ex){BusinessFeedback.Text=ex.Message;}
    }

    private async void OnRefreshSites(object sender, RoutedEventArgs e) => await RefreshSitesAsync();
    private async void OnSearchSites(object sender, RoutedEventArgs e) => await RefreshSitesAsync();
    private async Task RefreshSitesAsync(){try{using var c=await ConnectAsync();await LoadSitesAsync(c);BusinessFeedback.Text="Chantiers actualis\u00E9s.";}catch(Exception ex){BusinessFeedback.Text=ex.Message;}}
    private void OnNewSite(object sender,RoutedEventArgs e){_siteId=null;SiteGrid.SelectedItem=null;foreach(var b in new[]{SiteName,SiteAddress,SiteCity,SitePostal,SiteLatitude,SiteLongitude,SiteNotes})b.Clear();SiteStatus.SelectedIndex=1;SiteProgress.Text="0";}
    private async void OnSiteSelected(object sender,System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if(SiteGrid.SelectedItem is not ConstructionSiteDto x)return;
        _siteId=x.Id;SiteName.Text=x.Name;SiteAddress.Text=x.Address??"";SiteCity.Text=x.City??"";SitePostal.Text=x.PostalCode??"";
        SiteLatitude.Text=x.Latitude?.ToString(CultureInfo.InvariantCulture)??"";SiteLongitude.Text=x.Longitude?.ToString(CultureInfo.InvariantCulture)??"";SiteNotes.Text=x.Notes??"";SelectTag(SiteStatus,x.Status);SiteProgress.Text=x.Progress.ToString(CultureInfo.InvariantCulture);
        await LoadAttachmentsAsync("site", x.Id, SiteAttachments);
    }
    private async void OnSaveSite(object sender,RoutedEventArgs e)
    {
        if(string.IsNullOrWhiteSpace(SiteName.Text)){BusinessFeedback.Text="Le nom du chantier est obligatoire.";return;}
        if(!TryNullableDouble(SiteLatitude.Text,out var lat)||!TryNullableDouble(SiteLongitude.Text,out var lon)||!int.TryParse(SiteProgress.Text,out var progress)||progress is <0 or >100){BusinessFeedback.Text="Coordinates or progress are invalid.";return;}
        if(lat.HasValue!=lon.HasValue){BusinessFeedback.Text="Renseignez latitude et longitude ensemble.";return;}
        try{using var c=await ConnectAsync();var a=new JsonObject{["name"]=SiteName.Text.Trim(),["address"]=NullIfEmpty(SiteAddress.Text),["city"]=NullIfEmpty(SiteCity.Text),["postalCode"]=NullIfEmpty(SitePostal.Text),["latitude"]=lat.HasValue?JsonValue.Create(lat.Value):null,["longitude"]=lon.HasValue?JsonValue.Create(lon.Value):null,["notes"]=NullIfEmpty(SiteNotes.Text),["status"]=SelectedTag(SiteStatus,"active"),["progress"]=progress};
            if(_siteId is null)await c.CallAsync<ConstructionSiteDto>("site.create",a);else{a["id"]=_siteId;await c.CallAsync<ConstructionSiteDto>("site.update",a);}
            await LoadSitesAsync(c);BusinessFeedback.Text="Chantier enregistr\u00E9.";
        }catch(Exception ex){BusinessFeedback.Text="Enregistrement impossible : "+ex.Message;}
    }
    private async void OnArchiveSite(object sender,RoutedEventArgs e)
    {
        if(_siteId is null){BusinessFeedback.Text="S\u00E9lectionnez un chantier.";return;}
        if(MessageBox.Show("Archiver ce chantier ?","Confirmation",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)return;
        try{using var c=await ConnectAsync();await c.CallAsync<object>("site.archive",new JsonObject{["id"]=_siteId});OnNewSite(sender,e);await LoadSitesAsync(c);BusinessFeedback.Text="Chantier archiv\u00E9.";}catch(Exception ex){BusinessFeedback.Text=ex.Message;}
    }

    private async void OnRefreshProjects(object sender,RoutedEventArgs e)=>await RefreshProjectsAsync();
    private async void OnSearchProjects(object sender,RoutedEventArgs e)=>await RefreshProjectsAsync();
    private async Task RefreshProjectsAsync(){try{using var c=await ConnectAsync();await LoadProjectsAsync(c);BusinessFeedback.Text="Projets actualis\u00E9s.";}catch(Exception ex){BusinessFeedback.Text=ex.Message;}}
    private void OnNewProject(object sender,RoutedEventArgs e)
    {
        _projectId=null;ProjectGrid.SelectedItem=null;
        foreach(var b in new[]{ProjectName,ProjectClient,ProjectSite,ProjectManager,ProjectStart,ProjectEnd,ProjectBudget,ProjectNotes})b.Clear();
        ProjectCurrency.Text="DZD";ProjectProgress.Text="0";ProjectStatus.SelectedIndex=0;_teamRows.Clear();
        foreach(var x in _employees)_teamRows.Add(new TeamMemberEditorRow{EmployeeId=x.Id,DisplayName=$"{x.FirstName} {x.LastName}",Role=x.JobTitle});
    }
    private async void OnProjectSelected(object sender,System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if(ProjectGrid.SelectedItem is not ProjectDto x)return;
        _projectId=x.Id;ProjectName.Text=x.Name;ProjectClient.Text=x.ClientId??"";ProjectSite.Text=x.SiteId??"";ProjectManager.Text=x.ManagerEmployeeId??"";
        ProjectStart.Text=FormatDate(x.StartDateUtc);ProjectEnd.Text=FormatDate(x.EndDateUtc);ProjectBudget.Text=x.Budget?.ToString(CultureInfo.InvariantCulture)??"";
        ProjectCurrency.Text=x.Currency??"DZD";ProjectNotes.Text=x.Notes??"";ProjectProgress.Text=x.Progress.ToString(CultureInfo.InvariantCulture);SelectTag(ProjectStatus,x.Status);
        await LoadTeamAsync(x.Id);
        await LoadAttachmentsAsync("project", x.Id, ProjectAttachments);
    }
    private async Task LoadTeamAsync(string projectId)
    {
        try{using var c=await ConnectAsync();var assigned=await c.CallAsync<List<ProjectTeamMemberDto>>("project.team",new JsonObject{["projectId"]=projectId})??new();
            _teamRows.Clear();foreach(var emp in _employees){var m=assigned.FirstOrDefault(z=>z.EmployeeId==emp.Id);_teamRows.Add(new TeamMemberEditorRow{EmployeeId=emp.Id,DisplayName=$"{emp.FirstName} {emp.LastName}",IsMember=m is not null,Role=m?.Role??emp.JobTitle,IsLeader=m?.IsLeader??false});}}
        catch(Exception ex){BusinessFeedback.Text="\u00C9quipe indisponible : "+ex.Message;}
    }
    private async void OnSaveProject(object sender,RoutedEventArgs e)
    {
        if(string.IsNullOrWhiteSpace(ProjectName.Text)){BusinessFeedback.Text="Le nom du projet est obligatoire.";return;}
        if(!TryNullableDouble(ProjectBudget.Text,out var budget)||!int.TryParse(ProjectProgress.Text,out var progress)||progress is <0 or >100){BusinessFeedback.Text="Budget ou progression invalide.";return;}
        if(!TryDate(ProjectStart.Text,out var start)||!TryDate(ProjectEnd.Text,out var end)){BusinessFeedback.Text="Dates invalides. Utilisez AAAA-MM-JJ.";return;}
        try{using var c=await ConnectAsync();var a=new JsonObject{["name"]=ProjectName.Text.Trim(),["clientId"]=NullIfEmpty(ProjectClient.Text),["siteId"]=NullIfEmpty(ProjectSite.Text),["managerEmployeeId"]=NullIfEmpty(ProjectManager.Text),["startDateUtc"]=start.HasValue?JsonValue.Create(start.Value):null,["endDateUtc"]=end.HasValue?JsonValue.Create(end.Value):null,["budget"]=budget.HasValue?JsonValue.Create(budget.Value):null,["currency"]=NullIfEmpty(ProjectCurrency.Text),["status"]=SelectedTag(ProjectStatus,"planned"),["progress"]=progress,["notes"]=NullIfEmpty(ProjectNotes.Text)};
            if(_projectId is null)await c.CallAsync<ProjectDto>("project.create",a);else{a["id"]=_projectId;await c.CallAsync<ProjectDto>("project.update",a);}
            await LoadProjectsAsync(c);BusinessFeedback.Text="Projet enregistr\u00E9.";
        }catch(Exception ex){BusinessFeedback.Text="Enregistrement impossible : "+ex.Message;}
    }
    private async void OnArchiveProject(object sender,RoutedEventArgs e)
    {
        if(_projectId is null){BusinessFeedback.Text="S\u00E9lectionnez un projet.";return;}
        if(MessageBox.Show("Archiver ce projet ?","Confirmation",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)return;
        try{using var c=await ConnectAsync();await c.CallAsync<object>("project.archive",new JsonObject{["id"]=_projectId});OnNewProject(sender,e);await LoadProjectsAsync(c);BusinessFeedback.Text="Projet archiv\u00E9.";}catch(Exception ex){BusinessFeedback.Text=ex.Message;}
    }
    private async void OnSaveTeam(object sender,RoutedEventArgs e)
    {
        if(_projectId is null){BusinessFeedback.Text="Enregistrez ou s\u00E9lectionnez d'abord un projet.";return;}
        TeamGrid.CommitEdit();var members=new JsonArray();
        foreach(var row in _teamRows.Where(x=>x.IsMember))members.Add(new JsonObject{["employeeId"]=row.EmployeeId,["role"]=NullIfEmpty(row.Role),["isLeader"]=row.IsLeader});
        try{using var c=await ConnectAsync();await c.CallAsync<object>("project.team.set",new JsonObject{["projectId"]=_projectId,["members"]=members});BusinessFeedback.Text="\u00C9quipe du projet enregistr\u00E9e.";}
        catch(Exception ex){BusinessFeedback.Text="\u00C9quipe non modifi\u00E9e : "+ex.Message;}
    }

    private async Task LoadAttachmentsAsync(string type,string id,ListBox target)
    {
        try
        {
            using var c=await ConnectAsync();
            target.ItemsSource=await c.CallAsync<List<EntityAttachmentDto>>("entity.attachment.list",new JsonObject{["entityType"]=type,["entityId"]=id})??new();
            if(type=="employee")await LoadEmployeePhotoPreviewAsync(id);
        }
        catch(Exception ex){BusinessFeedback.Text="Documents indisponibles : "+ex.Message;}
    }

    private async Task AddAttachmentAsync(string type,string id,ListBox target)
    {
        var picker=new OpenFileDialog{Title="Choisir un document",CheckFileExists=true,Multiselect=false};
        if(picker.ShowDialog(this)!=true)return;
        var info=new FileInfo(picker.FileName);
        if(info.Length<=0||info.Length>5*1024*1024){BusinessFeedback.Text="Le fichier doit peser au maximum 5 Mo.";return;}
        try
        {
            var bytes=await File.ReadAllBytesAsync(picker.FileName);
            using var c=await ConnectAsync();
            var added=await c.CallAsync<EntityAttachmentDto>("entity.attachment.add",new JsonObject{
                ["entityType"]=type,["entityId"]=id,["name"]=Path.GetFileName(picker.FileName),
                ["mime"]=MimeFromExtension(Path.GetExtension(picker.FileName)),["contentBase64"]=Convert.ToBase64String(bytes)});
            var extension=Path.GetExtension(picker.FileName).ToLowerInvariant();
            if(type=="employee"&&added is not null&&extension is ".jpg" or ".jpeg" or ".png")
            {
                var photoArgs=BuildEmployeeArgs(added.BlobHash);photoArgs["id"]=id;
                await c.CallAsync<EmployeeDto>("employee.update",photoArgs);
                EmpPhoto.Text=added.BlobHash;
            }
            await LoadAttachmentsAsync(type,id,target);BusinessFeedback.Text="File uploaded and encrypted.";
        }
        catch(Exception ex){BusinessFeedback.Text="Ajout impossible : "+ex.Message;}
    }

    private async Task LoadEmployeePhotoPreviewAsync(string employeeId)
    {
        EmployeePhotoPreview.Source=null;
        if(string.IsNullOrWhiteSpace(EmpPhoto.Text))return;
        var attachment=(EmployeeAttachments.ItemsSource as IEnumerable<EntityAttachmentDto>)?.FirstOrDefault(x=>string.Equals(x.BlobHash,EmpPhoto.Text,StringComparison.OrdinalIgnoreCase));
        if(attachment is null)return;
        using var c=await ConnectAsync();
        var result=await c.CallAsync<JsonObject>("entity.attachment.download",new JsonObject{["id"]=attachment.Id,["entityType"]="employee",["entityId"]=employeeId});
        var encoded=result?["contentBase64"]?.GetValue<string>();
        if(string.IsNullOrWhiteSpace(encoded))return;
        var bytes=Convert.FromBase64String(encoded);
        using var stream=new MemoryStream(bytes);
        var bitmap=new BitmapImage();bitmap.BeginInit();bitmap.CacheOption=BitmapCacheOption.OnLoad;bitmap.StreamSource=stream;bitmap.EndInit();bitmap.Freeze();
        EmployeePhotoPreview.Source=bitmap;
    }

    private async Task OpenAttachmentAsync(string type,string id,ListBox target)
    {
        if(target.SelectedItem is not EntityAttachmentDto item){BusinessFeedback.Text="Select a file first.";return;}
        try
        {
            using var c=await ConnectAsync();
            var result=await c.CallAsync<JsonObject>("entity.attachment.download",new JsonObject{["id"]=item.Id,["entityType"]=type,["entityId"]=id});
            var encoded=result?["contentBase64"]?.GetValue<string>()??throw new InvalidOperationException("File content is missing.");
            var directory=Path.Combine(Path.GetTempPath(),"IDEAL","Attachments");Directory.CreateDirectory(directory);
            var path=Path.Combine(directory,Guid.NewGuid().ToString("N")+Path.GetExtension(item.Name));
            await File.WriteAllBytesAsync(path,Convert.FromBase64String(encoded));
            Process.Start(new ProcessStartInfo(path){UseShellExecute=true});
            BusinessFeedback.Text="File opened in the default application. Printing is available there.";
        }
        catch(Exception ex){BusinessFeedback.Text="Open failed: "+ex.Message;}
    }

    private async Task DownloadAttachmentAsync(string type,string id,ListBox target)
    {
        if(target.SelectedItem is not EntityAttachmentDto item){BusinessFeedback.Text="S\u00E9lectionnez un fichier.";return;}
        var picker=new SaveFileDialog{FileName=item.Name,Title="Enregistrer le fichier"};
        if(picker.ShowDialog(this)!=true)return;
        try
        {
            using var c=await ConnectAsync();
            var result=await c.CallAsync<JsonObject>("entity.attachment.download",new JsonObject{["id"]=item.Id,["entityType"]=type,["entityId"]=id});
            var encoded=result?["contentBase64"]?.GetValue<string>()??throw new InvalidOperationException("Contenu de fichier absent.");
            await File.WriteAllBytesAsync(picker.FileName,Convert.FromBase64String(encoded));
            BusinessFeedback.Text="Fichier t\u00E9l\u00E9charg\u00E9.";
        }
        catch(Exception ex){BusinessFeedback.Text="T\u00E9l\u00E9chargement impossible : "+ex.Message;}
    }

    private async Task DeleteAttachmentAsync(string type,string id,ListBox target)
    {
        if(target.SelectedItem is not EntityAttachmentDto item){BusinessFeedback.Text="S\u00E9lectionnez un fichier.";return;}
        if(MessageBox.Show($"Supprimer le fichier « {item.Name} » ?","Confirmation",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)return;
        try
        {
            using var c=await ConnectAsync();
            if(type=="employee"&&string.Equals(EmpPhoto.Text,item.BlobHash,StringComparison.OrdinalIgnoreCase))
            {
                var photoArgs=BuildEmployeeArgs(null);photoArgs["id"]=id;
                await c.CallAsync<EmployeeDto>("employee.update",photoArgs);EmpPhoto.Clear();
            }
            await c.CallAsync<object>("entity.attachment.delete",new JsonObject{["id"]=item.Id,["entityType"]=type,["entityId"]=id});
            await LoadAttachmentsAsync(type,id,target);BusinessFeedback.Text="File deleted.";
        }
        catch(Exception ex){BusinessFeedback.Text="Delete failed: "+ex.Message;}
    }

    private async void OnOpenEmployeeAttachment(object s,RoutedEventArgs e){if(_employeeId is not null)await OpenAttachmentAsync("employee",_employeeId,EmployeeAttachments);}
    private async void OnOpenSiteAttachment(object s,RoutedEventArgs e){if(_siteId is not null)await OpenAttachmentAsync("site",_siteId,SiteAttachments);}
    private async void OnOpenProjectAttachment(object s,RoutedEventArgs e){if(_projectId is not null)await OpenAttachmentAsync("project",_projectId,ProjectAttachments);}
    private async void OnAddEmployeeAttachment(object s,RoutedEventArgs e){if(_employeeId is null){BusinessFeedback.Text="Enregistrez d'abord la fiche employ\u00E9.";return;}await AddAttachmentAsync("employee",_employeeId,EmployeeAttachments);}
    private async void OnDownloadEmployeeAttachment(object s,RoutedEventArgs e){if(_employeeId is not null)await DownloadAttachmentAsync("employee",_employeeId,EmployeeAttachments);}
    private async void OnDeleteEmployeeAttachment(object s,RoutedEventArgs e){if(_employeeId is not null)await DeleteAttachmentAsync("employee",_employeeId,EmployeeAttachments);}
    private async void OnAddSiteAttachment(object s,RoutedEventArgs e){if(_siteId is null){BusinessFeedback.Text="Enregistrez d'abord le chantier.";return;}await AddAttachmentAsync("site",_siteId,SiteAttachments);}
    private async void OnDownloadSiteAttachment(object s,RoutedEventArgs e){if(_siteId is not null)await DownloadAttachmentAsync("site",_siteId,SiteAttachments);}
    private async void OnDeleteSiteAttachment(object s,RoutedEventArgs e){if(_siteId is not null)await DeleteAttachmentAsync("site",_siteId,SiteAttachments);}
    private async void OnAddProjectAttachment(object s,RoutedEventArgs e){if(_projectId is null){BusinessFeedback.Text="Enregistrez d'abord le projet.";return;}await AddAttachmentAsync("project",_projectId,ProjectAttachments);}
    private async void OnDownloadProjectAttachment(object s,RoutedEventArgs e){if(_projectId is not null)await DownloadAttachmentAsync("project",_projectId,ProjectAttachments);}
    private async void OnDeleteProjectAttachment(object s,RoutedEventArgs e){if(_projectId is not null)await DeleteAttachmentAsync("project",_projectId,ProjectAttachments);}

    private static string MimeFromExtension(string extension)=>extension.ToLowerInvariant() switch
    {
        ".pdf"=>"application/pdf",".jpg" or ".jpeg"=>"image/jpeg",".png"=>"image/png",".txt"=>"text/plain",
        ".doc"=>"application/msword",".docx"=>"application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        ".xls"=>"application/vnd.ms-excel",".xlsx"=>"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        _=>"application/octet-stream"
    };

    private JsonObject BuildEmployeeArgs(string? photoBlobId)=>new()
    {
        ["firstName"]=EmpFirst.Text.Trim(),["lastName"]=EmpLast.Text.Trim(),
        ["jobTitle"]=NullIfEmpty(EmpJob.Text),["email"]=NullIfEmpty(EmpEmail.Text),["phone"]=NullIfEmpty(EmpPhone.Text),
        ["address"]=NullIfEmpty(EmpAddress.Text),["emergencyName"]=NullIfEmpty(EmpEmergencyName.Text),
        ["emergencyPhone"]=NullIfEmpty(EmpEmergencyPhone.Text),["bankDetails"]=NullIfEmpty(EmpBank.Text),
        ["insuranceDetails"]=NullIfEmpty(EmpInsurance.Text),["photoBlobId"]=photoBlobId,
        ["status"]=SelectedTag(EmpStatus,"active"),["notes"]=NullIfEmpty(EmpNotes.Text)
    };

    private static string? NullIfEmpty(string? value)=>string.IsNullOrWhiteSpace(value)?null:value.Trim();
    private static bool TryNullableDouble(string value,out double? result)
    {
        result=null;if(string.IsNullOrWhiteSpace(value))return true;
        if(double.TryParse(value,CultureInfo.InvariantCulture,out var parsed)&&double.IsFinite(parsed)){result=parsed;return true;}
        return false;
    }
    private static bool TryDate(string value,out long? result)
    {
        result=null;if(string.IsNullOrWhiteSpace(value))return true;
        if(DateTime.TryParseExact(value.Trim(),"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var date))
        {result=new DateTimeOffset(DateTime.SpecifyKind(date,DateTimeKind.Local)).ToUnixTimeMilliseconds();return true;}
        return false;
    }
    private static string FormatDate(long? value)=>value.HasValue?DateTimeOffset.FromUnixTimeMilliseconds(value.Value).ToLocalTime().ToString("yyyy-MM-dd"): "";
    private static string SelectedTag(System.Windows.Controls.ComboBox combo,string fallback)=>(combo.SelectedItem as System.Windows.Controls.ComboBoxItem)?.Tag?.ToString()??fallback;
    private static void SelectTag(System.Windows.Controls.ComboBox combo,string value)
    {foreach(var item in combo.Items.OfType<System.Windows.Controls.ComboBoxItem>())if(item.Tag?.ToString()==value){combo.SelectedItem=item;return;}combo.SelectedIndex=0;}
}