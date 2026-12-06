using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Ideal.Data;

public sealed record FinancialInvoiceRecord(
    string Id,string InvoiceType,string? InvoiceNumber,string? ClientId,string? ContractId,string? ProjectId,
    string Status,decimal HtAmount,decimal TvaRate,decimal TvaAmount,decimal TtcAmount,decimal PaidAmount,
    decimal OutstandingAmount,string Currency,long? IssuedAtUtc,long? DueAtUtc,string? Notes,
    long CreatedAtUtc,long UpdatedAtUtc,long? DeletedAtUtc);
public sealed record InvoicePaymentRecord(string Id,string InvoiceId,decimal Amount,long PaidAtUtc,string? Method,string? Reference,string? Notes,long CreatedAtUtc);
public sealed record InvoiceLineRecord(string Id,string InvoiceId,string Description,decimal Quantity,decimal UnitPriceHt,decimal LineTotalHt,int Position);

/// <summary>Exact-cent financial calculations, configurable VAT and auditable partial-payment ledger.</summary>
public sealed class InvoiceFinancialService(DatabaseFactory factory)
{
    private const string DefaultRate = "19.00";
    private const string InvoiceColumns = "id,invoice_type,invoice_number,client_id,contract_id,project_id,status,ht_amount,tva_rate,tva_amount,ttc_amount,currency,issued_at,due_at,notes,created_at,updated_at,deleted_at,(SELECT COALESCE(SUM(CAST(p.amount AS REAL)),0) FROM invoice_payment p WHERE p.invoice_id=invoice.id)";
    private static long Now()=>DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    private static string Money(decimal value)=>decimal.Round(value,2,MidpointRounding.AwayFromZero).ToString("0.00",CultureInfo.InvariantCulture);
    private static decimal Parse(SqliteDataReader r,int i)=>decimal.Parse(r.GetString(i),CultureInfo.InvariantCulture);

    public decimal GetTaxRate()
    {
        using var c=factory.Open();using var q=c.CreateCommand();q.CommandText="SELECT value FROM app_setting WHERE key='finance.tva_rate';";
        var value=q.ExecuteScalar() as string;
        return decimal.TryParse(value,NumberStyles.Number,CultureInfo.InvariantCulture,out var rate)?rate:19m;
    }

    public void SetTaxRate(decimal rate)
    {
        if(rate<0||rate>100)throw new ArgumentOutOfRangeException(nameof(rate),"Le taux de TVA doit \u00EAtre compris entre 0 et 100 %.");
        using var c=factory.Open();using var q=c.CreateCommand();
        q.CommandText="INSERT INTO app_setting(key,value,updated_at) VALUES('finance.tva_rate',$v,$t) ON CONFLICT(key) DO UPDATE SET value=excluded.value,updated_at=excluded.updated_at;";
        q.Parameters.AddWithValue("$v",Money(rate));q.Parameters.AddWithValue("$t",Now());q.ExecuteNonQuery();
    }

    public static (decimal Tva,decimal Ttc) Calculate(decimal ht,decimal rate)
    {
        ValidateAmounts(ht,rate);
        var tva=decimal.Round(ht*rate/100m,2,MidpointRounding.AwayFromZero);
        return(tva,ht+tva);
    }

    public FinancialInvoiceRecord Create(string type,string clientId,string? contractId=null,string? projectId=null,decimal htAmount=0,decimal? tvaRate=null,string currency="DZD",long? issuedAtUtc=null,long? dueAtUtc=null,string? notes=null)
    {
        ValidateType(type);ValidateAmounts(htAmount,tvaRate??GetTaxRate());ValidateDates(issuedAtUtc,dueAtUtc);
        if(string.IsNullOrWhiteSpace(clientId))throw new ArgumentException("Le client est obligatoire.",nameof(clientId));
        if(string.IsNullOrWhiteSpace(currency)||currency.Trim().Length>8)throw new ArgumentException("Devise invalide.",nameof(currency));
        var rate=tvaRate??GetTaxRate();var(tva,ttc)=Calculate(htAmount,rate);var id=Guid.NewGuid().ToString("N");var now=Now();
        using var c=factory.Open();using var tx=c.BeginTransaction();
        var number=NextNumber(c,tx,type,now);
        using var q=c.CreateCommand();q.Transaction=tx;
        q.CommandText="INSERT INTO invoice(id,number,invoice_type,invoice_number,client_id,contract_id,project_id,status,amount,currency,issued_at,due_at,notes,ht_amount,tva_rate,tva_amount,ttc_amount,created_at,updated_at) VALUES($id,$num,$type,$inum,$client,$contract,$project,'draft',$ttc,$currency,$issued,$due,$notes,$ht,$rate,$tva,$ttc,$now,$now);";
        q.Parameters.AddWithValue("$id",id);q.Parameters.AddWithValue("$num",number);q.Parameters.AddWithValue("$type",type);q.Parameters.AddWithValue("$inum",number);
        q.Parameters.AddWithValue("$client",clientId.Trim());q.Parameters.AddWithValue("$contract",(object?)Blank(contractId)??DBNull.Value);q.Parameters.AddWithValue("$project",(object?)Blank(projectId)??DBNull.Value);
        q.Parameters.AddWithValue("$ttc",decimal.ToDouble(ttc));q.Parameters.AddWithValue("$currency",currency.Trim());q.Parameters.AddWithValue("$issued",(object?)issuedAtUtc??DBNull.Value);
        q.Parameters.AddWithValue("$due",(object?)dueAtUtc??DBNull.Value);q.Parameters.AddWithValue("$notes",(object?)Blank(notes)??DBNull.Value);
        q.Parameters.AddWithValue("$ht",Money(htAmount));q.Parameters.AddWithValue("$rate",Money(rate));q.Parameters.AddWithValue("$tva",Money(tva));q.Parameters.AddWithValue("$now",now);
        q.ExecuteNonQuery();tx.Commit();return Get(id)!;
    }

    public FinancialInvoiceRecord? Update(string id,string clientId,string? contractId,string? projectId,decimal htAmount,decimal? tvaRate,string currency,long? issuedAtUtc,long? dueAtUtc,string? notes)
    {
        if(string.IsNullOrWhiteSpace(clientId))throw new ArgumentException("Le client est obligatoire.",nameof(clientId));
        var rate=tvaRate??GetTaxRate();ValidateAmounts(htAmount,rate);ValidateDates(issuedAtUtc,dueAtUtc);
        if(string.IsNullOrWhiteSpace(currency)||currency.Trim().Length>8)throw new ArgumentException("Devise invalide.",nameof(currency));
        var(tva,ttc)=Calculate(htAmount,rate);using var c=factory.Open();using var tx=c.BeginTransaction();
        using(var check=c.CreateCommand()){check.Transaction=tx;check.CommandText="SELECT status FROM invoice WHERE id=$id AND deleted_at IS NULL;";check.Parameters.AddWithValue("$id",id);var status=check.ExecuteScalar() as string;if(status is null)return null;if(status is "paid" or "partial")throw new InvalidOperationException("Un document ayant re\u00E7u un paiement ne peut plus \u00EAtre modifi\u00E9.");}
        using var q=c.CreateCommand();q.Transaction=tx;
        q.CommandText="UPDATE invoice SET client_id=$client,contract_id=$contract,project_id=$project,ht_amount=$ht,tva_rate=$rate,tva_amount=$tva,ttc_amount=$ttc,amount=$amount,currency=$currency,issued_at=$issued,due_at=$due,notes=$notes,updated_at=$now WHERE id=$id AND deleted_at IS NULL;";
        q.Parameters.AddWithValue("$id",id);q.Parameters.AddWithValue("$client",clientId.Trim());q.Parameters.AddWithValue("$contract",(object?)Blank(contractId)??DBNull.Value);
        q.Parameters.AddWithValue("$project",(object?)Blank(projectId)??DBNull.Value);q.Parameters.AddWithValue("$ht",Money(htAmount));q.Parameters.AddWithValue("$rate",Money(rate));
        q.Parameters.AddWithValue("$tva",Money(tva));q.Parameters.AddWithValue("$ttc",Money(ttc));q.Parameters.AddWithValue("$amount",decimal.ToDouble(ttc));
        q.Parameters.AddWithValue("$currency",currency.Trim());q.Parameters.AddWithValue("$issued",(object?)issuedAtUtc??DBNull.Value);q.Parameters.AddWithValue("$due",(object?)dueAtUtc??DBNull.Value);
        q.Parameters.AddWithValue("$notes",(object?)Blank(notes)??DBNull.Value);q.Parameters.AddWithValue("$now",Now());q.ExecuteNonQuery();tx.Commit();return Get(id);
    }

    public FinancialInvoiceRecord? Get(string id)
    {
        using var c=factory.Open();using var q=c.CreateCommand();q.CommandText=$"SELECT {InvoiceColumns} FROM invoice WHERE id=$id AND deleted_at IS NULL;";q.Parameters.AddWithValue("$id",id);
        using var r=q.ExecuteReader();return r.Read()?ReadInvoice(r):null;
    }

    public IReadOnlyList<FinancialInvoiceRecord> List(string? search=null,string? type=null,string? status=null,bool includeDeleted=false)
    {
        if(type is not null&&type!=""&&type is not("invoice" or "quotation"))throw new ArgumentException("Type de document financier invalide.",nameof(type));
        using var c=factory.Open();using var q=c.CreateCommand();
        q.CommandText=$"SELECT {InvoiceColumns} FROM invoice WHERE ($all=1 OR deleted_at IS NULL) AND ($type='' OR invoice_type=$type) AND ($status='' OR status=$status) AND ($s='' OR lower(coalesce(invoice_number,'')||' '||coalesce(notes,'')||' '||coalesce(currency,'')) LIKE '%'||lower($s)||'%') ORDER BY created_at DESC;";
        q.Parameters.AddWithValue("$all",includeDeleted?1:0);q.Parameters.AddWithValue("$type",type??"");q.Parameters.AddWithValue("$status",status??"");q.Parameters.AddWithValue("$s",search?.Trim()??"");
        using var r=q.ExecuteReader();var rows=new List<FinancialInvoiceRecord>();while(r.Read())rows.Add(ReadInvoice(r));return rows;
    }

    public bool Issue(string id)
    {
        using var c=factory.Open();using var q=c.CreateCommand();q.CommandText="UPDATE invoice SET status='issued',updated_at=$now WHERE id=$id AND deleted_at IS NULL AND status='draft';";
        q.Parameters.AddWithValue("$now",Now());q.Parameters.AddWithValue("$id",id);return q.ExecuteNonQuery()==1;
    }

    public InvoicePaymentRecord AddPayment(string invoiceId,decimal amount,long paidAtUtc,string? method=null,string? reference=null,string? notes=null)
    {
        if(amount<=0||amount>decimal.MaxValue/100m)throw new ArgumentOutOfRangeException(nameof(amount),"Le paiement doit \u00EAtre strictement positif.");
        using var c=factory.Open();using var tx=c.BeginTransaction();
        using var read=c.CreateCommand();read.Transaction=tx;read.CommandText="SELECT ttc_amount,status FROM invoice WHERE id=$id AND deleted_at IS NULL AND invoice_type='invoice';";read.Parameters.AddWithValue("$id",invoiceId);
        using var r=read.ExecuteReader();if(!r.Read())throw new KeyNotFoundException("Facture introuvable.");var total=decimal.Parse(r.GetString(0),CultureInfo.InvariantCulture);var status=r.GetString(1);r.Close();
        if(status is "draft" or "cancelled")throw new InvalidOperationException("La facture doit \u00EAtre \u00E9mise avant l'enregistrement d'un paiement.");
        var paid=PaidTotal(c,tx,invoiceId);if(decimal.Round(paid+amount,2,MidpointRounding.AwayFromZero)>total)throw new InvalidOperationException("Le paiement d\u00E9passe le solde restant.");
        var id=Guid.NewGuid().ToString("N");var now=Now();using var q=c.CreateCommand();q.Transaction=tx;
        q.CommandText="INSERT INTO invoice_payment(id,invoice_id,amount,paid_at,method,reference,notes,created_at) VALUES($id,$invoice,$amount,$date,$method,$ref,$notes,$now);";
        q.Parameters.AddWithValue("$id",id);q.Parameters.AddWithValue("$invoice",invoiceId);q.Parameters.AddWithValue("$amount",Money(amount));q.Parameters.AddWithValue("$date",paidAtUtc);
        q.Parameters.AddWithValue("$method",(object?)Blank(method)??DBNull.Value);q.Parameters.AddWithValue("$ref",(object?)Blank(reference)??DBNull.Value);q.Parameters.AddWithValue("$notes",(object?)Blank(notes)??DBNull.Value);q.Parameters.AddWithValue("$now",now);q.ExecuteNonQuery();
        var newPaid=paid+amount;var newStatus=newPaid==total?"paid":"partial";
        using var update=c.CreateCommand();update.Transaction=tx;update.CommandText="UPDATE invoice SET status=$s,paid_at=$date,updated_at=$now WHERE id=$id;";
        update.Parameters.AddWithValue("$s",newStatus);update.Parameters.AddWithValue("$date",paidAtUtc);update.Parameters.AddWithValue("$now",now);update.Parameters.AddWithValue("$id",invoiceId);update.ExecuteNonQuery();
        tx.Commit();return new InvoicePaymentRecord(id,invoiceId,amount,paidAtUtc,Blank(method),Blank(reference),Blank(notes),now);
    }

    public IReadOnlyList<InvoicePaymentRecord> Payments(string invoiceId)
    {
        using var c=factory.Open();using var q=c.CreateCommand();q.CommandText="SELECT id,invoice_id,amount,paid_at,method,reference,notes,created_at FROM invoice_payment WHERE invoice_id=$id ORDER BY paid_at,id;";
        q.Parameters.AddWithValue("$id",invoiceId);using var r=q.ExecuteReader();var rows=new List<InvoicePaymentRecord>();
        while(r.Read())rows.Add(new InvoicePaymentRecord(r.GetString(0),r.GetString(1),Parse(r,2),r.GetInt64(3),N(r,4),N(r,5),N(r,6),r.GetInt64(7)));return rows;
    }

    public InvoiceLineRecord AddLine(string invoiceId,string description,decimal quantity,decimal unitPriceHt,int position=0)
    {
        if(string.IsNullOrWhiteSpace(description)||description.Trim().Length>500)throw new ArgumentException("Description obligatoire (500 caract\u00E8res maximum).",nameof(description));
        if(quantity<=0||quantity>1000000)throw new ArgumentOutOfRangeException(nameof(quantity));
        if(unitPriceHt<0)throw new ArgumentOutOfRangeException(nameof(unitPriceHt));
        using var c=factory.Open();using var tx=c.BeginTransaction();
        EnsureEditable(c,tx,invoiceId);
        var id=Guid.NewGuid().ToString("N");var total=decimal.Round(quantity*unitPriceHt,2,MidpointRounding.AwayFromZero);
        using var q=c.CreateCommand();q.Transaction=tx;q.CommandText="INSERT INTO invoice_line(id,invoice_id,description,quantity,unit_price_ht,line_total_ht,position) VALUES($id,$invoice,$d,$q,$u,$t,$p);";
        q.Parameters.AddWithValue("$id",id);q.Parameters.AddWithValue("$invoice",invoiceId);q.Parameters.AddWithValue("$d",description.Trim());q.Parameters.AddWithValue("$q",Money(quantity));q.Parameters.AddWithValue("$u",Money(unitPriceHt));q.Parameters.AddWithValue("$t",Money(total));q.Parameters.AddWithValue("$p",position);q.ExecuteNonQuery();
        RecalculateFromLines(c,tx,invoiceId);tx.Commit();return new InvoiceLineRecord(id,invoiceId,description.Trim(),quantity,unitPriceHt,total,position);
    }

    public IReadOnlyList<InvoiceLineRecord> Lines(string invoiceId)
    {
        using var c=factory.Open();using var q=c.CreateCommand();q.CommandText="SELECT id,invoice_id,description,quantity,unit_price_ht,line_total_ht,position FROM invoice_line WHERE invoice_id=$id ORDER BY position,id;";
        q.Parameters.AddWithValue("$id",invoiceId);using var r=q.ExecuteReader();var rows=new List<InvoiceLineRecord>();while(r.Read())rows.Add(new InvoiceLineRecord(r.GetString(0),r.GetString(1),r.GetString(2),Parse(r,3),Parse(r,4),Parse(r,5),r.GetInt32(6)));return rows;
    }

    public bool Archive(string id){using var c=factory.Open();using var q=c.CreateCommand();q.CommandText="UPDATE invoice SET deleted_at=$t,updated_at=$t WHERE id=$id AND deleted_at IS NULL;";q.Parameters.AddWithValue("$t",Now());q.Parameters.AddWithValue("$id",id);return q.ExecuteNonQuery()==1;}

    private static void EnsureEditable(SqliteConnection c,SqliteTransaction tx,string id)
    {
        using var q=c.CreateCommand();q.Transaction=tx;q.CommandText="SELECT status FROM invoice WHERE id=$id AND deleted_at IS NULL;";q.Parameters.AddWithValue("$id",id);
        var status=q.ExecuteScalar() as string;if(status is null)throw new KeyNotFoundException("Document financier introuvable.");
        if(status is "paid" or "partial" or "cancelled")throw new InvalidOperationException("Les lignes d'un document pay\u00E9 ou cl\u00F4tur\u00E9 ne peuvent plus \u00EAtre modifi\u00E9es.");
        using var p=c.CreateCommand();p.Transaction=tx;p.CommandText="SELECT count(*) FROM invoice_payment WHERE invoice_id=$id;";p.Parameters.AddWithValue("$id",id);
        if(Convert.ToInt32(p.ExecuteScalar())>0)throw new InvalidOperationException("Les lignes ne peuvent plus \u00EAtre modifi\u00E9es apr\u00E8s un paiement.");
    }
    private static void RecalculateFromLines(SqliteConnection c,SqliteTransaction tx,string id)
    {
        using var q=c.CreateCommand();q.Transaction=tx;q.CommandText="SELECT line_total_ht FROM invoice_line WHERE invoice_id=$id;";q.Parameters.AddWithValue("$id",id);
        decimal ht=0;using(var r=q.ExecuteReader())while(r.Read())ht+=Parse(r,0);
        using var get=c.CreateCommand();get.Transaction=tx;get.CommandText="SELECT tva_rate FROM invoice WHERE id=$id;";get.Parameters.AddWithValue("$id",id);var rate=decimal.Parse((string)get.ExecuteScalar()!,CultureInfo.InvariantCulture);
        var(tva,ttc)=Calculate(ht,rate);using var update=c.CreateCommand();update.Transaction=tx;
        update.CommandText="UPDATE invoice SET ht_amount=$ht,tva_amount=$tva,ttc_amount=$ttc,amount=$amount,updated_at=$now WHERE id=$id;";
        update.Parameters.AddWithValue("$ht",Money(ht));update.Parameters.AddWithValue("$tva",Money(tva));update.Parameters.AddWithValue("$ttc",Money(ttc));update.Parameters.AddWithValue("$amount",decimal.ToDouble(ttc));update.Parameters.AddWithValue("$now",Now());update.Parameters.AddWithValue("$id",id);update.ExecuteNonQuery();
    }
    private static decimal PaidTotal(SqliteConnection c,SqliteTransaction tx,string id)
    {
        using var q=c.CreateCommand();q.Transaction=tx;q.CommandText="SELECT amount FROM invoice_payment WHERE invoice_id=$id;";q.Parameters.AddWithValue("$id",id);
        decimal total=0;using var r=q.ExecuteReader();while(r.Read())total+=Parse(r,0);return total;
    }
    private static string NextNumber(SqliteConnection c,SqliteTransaction tx,string type,long now)
    {
        var year=DateTimeOffset.FromUnixTimeMilliseconds(now).UtcDateTime.Year;var prefix=(type=="quotation"?"DEV-":"FAC-")+year+"-";
        using var q=c.CreateCommand();q.Transaction=tx;q.CommandText="SELECT invoice_number FROM invoice WHERE invoice_number LIKE $p;";q.Parameters.AddWithValue("$p",prefix+"%");
        var max=0;using var r=q.ExecuteReader();while(r.Read()){var value=r.GetString(0);if(int.TryParse(value[prefix.Length..],out var n)&&n>max)max=n;}
        return prefix+(max+1).ToString("D6",CultureInfo.InvariantCulture);
    }
    private static FinancialInvoiceRecord ReadInvoice(SqliteDataReader r)
    {
        var ht=decimal.Parse(r.GetString(7),CultureInfo.InvariantCulture);var rate=decimal.Parse(r.GetString(8),CultureInfo.InvariantCulture);
        var tva=decimal.Parse(r.GetString(9),CultureInfo.InvariantCulture);var ttc=decimal.Parse(r.GetString(10),CultureInfo.InvariantCulture);
        var paid=decimal.Round(Convert.ToDecimal(r.GetDouble(18)),2,MidpointRounding.AwayFromZero);
        return new FinancialInvoiceRecord(r.GetString(0),r.GetString(1),N(r,2),N(r,3),N(r,4),N(r,5),r.GetString(6),ht,rate,tva,ttc,paid,Math.Max(0m,ttc-paid),N(r,11)??"DZD",r.IsDBNull(12)?null:r.GetInt64(12),r.IsDBNull(13)?null:r.GetInt64(13),N(r,14),r.GetInt64(15),r.GetInt64(16),r.IsDBNull(17)?null:r.GetInt64(17));
    }
    private static void ValidateType(string type){if(type is not("invoice" or "quotation"))throw new ArgumentException("Le type doit \u00EAtre invoice ou quotation.",nameof(type));}
    private static void ValidateAmounts(decimal ht,decimal rate){if(ht<0||ht>999999999999m)throw new ArgumentOutOfRangeException(nameof(ht));if(rate<0||rate>100)throw new ArgumentOutOfRangeException(nameof(rate));}
    private static void ValidateDates(long? issue,long? due){if(issue.HasValue&&due.HasValue&&due.Value<issue.Value)throw new ArgumentException("L'\u00E9ch\u00E9ance ne peut pas pr\u00E9c\u00E9der la date d'\u00E9mission.");}
    private static string? Blank(string? s)=>string.IsNullOrWhiteSpace(s)?null:s.Trim();
    private static string? N(SqliteDataReader r,int i)=>r.IsDBNull(i)?null:r.GetString(i);
}
