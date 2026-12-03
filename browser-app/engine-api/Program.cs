using Cpts321;
using System.Collections.Concurrent;
using System.Threading.RateLimiting;
using System.Xml;
using Microsoft.AspNetCore.RateLimiting;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p.WithOrigins("http://localhost:5173").AllowAnyHeader().AllowAnyMethod()));
var dataDirectory = Environment.GetEnvironmentVariable("SPREADSHEET_DATA_DIR")
    ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SpreadsheetBrowser", "sessions");
var idleDays = int.TryParse(Environment.GetEnvironmentVariable("SPREADSHEET_SESSION_IDLE_DAYS"), out var configuredDays) && configuredDays > 0
    ? configuredDays : 30;
var maxSessions = ReadPositiveInt("SPREADSHEET_MAX_ACTIVE_SESSIONS", 100);
var maxStorageMb = ReadPositiveInt("SPREADSHEET_MAX_STORAGE_MB", 256);
var memoryIdleMinutes = ReadPositiveInt("SPREADSHEET_MEMORY_IDLE_MINUTES", 30);
var store = new SessionStore(dataDirectory, TimeSpan.FromDays(idleDays), maxSessions, maxStorageMb * 1024L * 1024, TimeSpan.FromMinutes(memoryIdleMinutes));
const long maxImportBytes = 10 * 1024 * 1024;
const long maxApiRequestBytes = 64 * 1024;
const int maxCellTextLength = 4096;
builder.Services.AddSingleton(store);
builder.Services.AddHostedService<SessionCleanupService>();
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode=StatusCodes.Status429TooManyRequests;
    options.GlobalLimiter=PartitionedRateLimiter.Create<HttpContext,string>(_=>RateLimitPartition.GetTokenBucketLimiter(
        "all-clients",
        _=>new TokenBucketRateLimiterOptions
        {
            TokenLimit=1000,
            TokensPerPeriod=600,
            ReplenishmentPeriod=TimeSpan.FromMinutes(1),
            AutoReplenishment=true,
            QueueLimit=0,
        }));
    options.AddPolicy("per-client", context => RateLimitPartition.GetTokenBucketLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown-client",
        _ => new TokenBucketRateLimiterOptions
        {
            TokenLimit=120,
            TokensPerPeriod=60,
            ReplenishmentPeriod=TimeSpan.FromMinutes(1),
            AutoReplenishment=true,
            QueueLimit=0,
        }));
    options.AddConcurrencyLimiter("api-concurrency", limiter =>
    {
        limiter.PermitLimit=64;
        limiter.QueueLimit=0;
    });
    options.AddConcurrencyLimiter("xml-import-concurrency", limiter =>
    {
        limiter.PermitLimit=2;
        limiter.QueueLimit=0;
    });
});
var app = builder.Build();
app.Use(async (context, next) =>
{
    var bodyLimit = context.Request.Path.Value?.EndsWith("/load", StringComparison.Ordinal) == true
        ? maxImportBytes : maxApiRequestBytes;
    var requestSizeFeature = context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>();
    if (requestSizeFeature is { IsReadOnly: false }) requestSizeFeature.MaxRequestBodySize = bodyLimit;
    await next();
});
app.UseCors();
app.UseRateLimiter();

var api = app.MapGroup("/api/{sessionId:guid}");
api.RequireRateLimiting("per-client");
api.RequireRateLimiting("api-concurrency");
api.MapGet("/sheet", (Guid sessionId) => WithSession(store, sessionId, entry => Results.Ok(State(entry.Sheet))));
api.MapPut("/cell/{row:int}/{column:int}", (Guid sessionId, int row, int column, CellChange change) =>
{
    if(change.Text?.Length>maxCellTextLength)return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
    return WithSession(store, sessionId, entry => { var cell=entry.Sheet.GetCell(row,column); if(cell is null)return Results.NotFound(); entry.Sheet.SetCellText(cell,change.Text ?? ""); return Results.Ok(State(entry.Sheet)); }, persist: true);
});
api.MapPost("/color", (Guid sessionId, ColorChangeBatch change) => WithSession(store, sessionId, entry => { var cells=change.Cells.Select(c=>entry.Sheet.GetCell(c.Row,c.Column)).ToArray(); if(cells.Length==0||cells.Any(c=>c is null))return Results.BadRequest(); entry.Sheet.SetCellBGColor(cells!,change.Color); return Results.Ok(State(entry.Sheet)); }, persist: true));
api.MapPost("/undo", (Guid sessionId) => WithSession(store, sessionId, entry => { if(entry.Sheet.Undos)entry.Sheet.Undo(); return Results.Ok(State(entry.Sheet)); }, persist: true));
api.MapPost("/redo", (Guid sessionId) => WithSession(store, sessionId, entry => { if(entry.Sheet.Redos)entry.Sheet.Redo(); return Results.Ok(State(entry.Sheet)); }, persist: true));
api.MapGet("/save", (Guid sessionId) => WithSession(store, sessionId, entry => { using var stream=new MemoryStream(); entry.Sheet.SaveXml(stream); return Results.File(stream.ToArray(),"application/xml","spreadsheet.srr_xml"); }));
api.MapPost("/load", async (Guid sessionId, HttpRequest request) => {
    if(request.ContentLength>maxImportBytes)return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
    using var stream=new MemoryStream();
    if(!await CopyLimitedAsync(request.Body,stream,maxImportBytes,request.HttpContext.RequestAborted))return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
    stream.Position=0;
    try
    {
        return WithSession(store, sessionId, entry => { SpreadsheetXmlImport.LoadInto(entry.Sheet,stream); return Results.Ok(State(entry.Sheet)); }, persist: true);
    }
    catch(Exception exception) when(exception is XmlException or FormatException or OverflowException)
    {
        return Results.BadRequest("Invalid or unsafe spreadsheet XML.");
    }
}).RequireRateLimiting("xml-import-concurrency");
app.Run("http://localhost:5174");

static IResult WithSession(SessionStore store, Guid id, Func<SessionEntry, IResult> action, bool persist = false)
{
    try
    {
        var entry=store.Get(id);
        lock(entry.Gate)
        {
            var result=action(entry);
            if(persist)store.Persist(id,entry);
            else store.Touch(id,entry);
            return result;
        }
    }
    catch(SessionCapacityException){return Results.StatusCode(StatusCodes.Status429TooManyRequests);}
    catch(StorageCapacityException){return Results.StatusCode(StatusCodes.Status507InsufficientStorage);}
}

static int ReadPositiveInt(string name, int defaultValue) =>
    int.TryParse(Environment.GetEnvironmentVariable(name), out int value) && value > 0 ? value : defaultValue;

static async Task<bool> CopyLimitedAsync(Stream input, Stream output, long maxBytes, CancellationToken cancellationToken)
{
    byte[] buffer=new byte[81920];
    long total=0;
    int count;
    while((count=await input.ReadAsync(buffer,cancellationToken))>0)
    {
        total+=count;
        if(total>maxBytes)return false;
        await output.WriteAsync(buffer.AsMemory(0,count),cancellationToken);
    }
    return true;
}

static object State(Spreadsheet sheet)
{
    var cells=Enumerable.Range(0,sheet.RowCount)
        .Select(row=>Enumerable.Range(0,sheet.ColumnCount)
            .Select(column=>
            {
                var cell=sheet.GetCell(row,column);
                return new { text=cell.Text??"", value=cell.Value??"", color="#"+(cell.BGColor&0xffffff).ToString("x6") };
            }).ToArray())
        .ToArray();
    return new { rows=sheet.RowCount, columns=sheet.ColumnCount, canUndo=sheet.Undos, canRedo=sheet.Redos, cells };
}
record CellChange(string? Text);
record ColorChange(uint Color);
record CellPosition(int Row, int Column);
record ColorChangeBatch(CellPosition[] Cells, uint Color);

sealed class SessionEntry(Spreadsheet sheet)
{
    public Spreadsheet Sheet { get; } = sheet;
    public object Gate { get; } = new();
    public DateTime LastAccessUtc { get; set; } = DateTime.UtcNow;
}

sealed class SessionStore
{
    private readonly string directory;
    private readonly TimeSpan idleLifetime;
    private readonly int maxSessions;
    private readonly long maxStorageBytes;
    private readonly TimeSpan memoryIdleLifetime;
    private readonly ConcurrentDictionary<Guid, SessionEntry> sessions;
    private readonly object sessionsGate = new();
    private readonly object storageGate = new();

    public SessionStore(string directory, TimeSpan idleLifetime, int maxSessions, long maxStorageBytes, TimeSpan memoryIdleLifetime)
    {
        this.directory=directory;
        this.idleLifetime=idleLifetime;
        this.maxSessions=maxSessions;
        this.maxStorageBytes=maxStorageBytes;
        this.memoryIdleLifetime=memoryIdleLifetime;
        this.sessions=LoadSessions(directory,idleLifetime,maxSessions);
    }

    public SessionEntry Get(Guid id)
    {
        lock(sessionsGate)
        {
            if(sessions.TryGetValue(id,out var existing))return existing;
            EvictIdleMemorySessions();
            if(sessions.Count>=maxSessions)throw new SessionCapacityException();

            var path=PathFor(id);
            SessionEntry entry;
            if(File.Exists(path)&&DateTime.UtcNow-File.GetLastWriteTimeUtc(path)<=idleLifetime)
            {
                var sheet=new Spreadsheet(50,26);
                using var stream=File.OpenRead(path);
                SpreadsheetXmlImport.LoadInto(sheet,stream);
                entry=new SessionEntry(sheet){LastAccessUtc=File.GetLastWriteTimeUtc(path)};
            }
            else
            {
                if(File.Exists(path))File.Delete(path);
                entry=new SessionEntry(new Spreadsheet(50,26));
            }

            sessions[id]=entry;
            return entry;
        }
    }

    public void Touch(Guid id, SessionEntry entry)
    {
        entry.LastAccessUtc=DateTime.UtcNow;
        var path=PathFor(id);
        if(File.Exists(path))
        {
            File.SetLastWriteTimeUtc(path,DateTime.UtcNow);
        }
        else
        {
            Persist(id,entry);
        }
    }

    public void Persist(Guid id, SessionEntry entry)
    {
        lock(storageGate)
        {
            Directory.CreateDirectory(directory);
            var target=PathFor(id);
            var temporary=target+".tmp";
            try
            {
                using(var stream=new FileStream(temporary,FileMode.Create,FileAccess.Write,FileShare.None))entry.Sheet.SaveXml(stream);
                long existing=File.Exists(target)?new FileInfo(target).Length:0;
                long total=Directory.EnumerateFiles(directory,"*.srr_xml").Sum(file=>new FileInfo(file).Length);
                long newLength=new FileInfo(temporary).Length;
                if(total-existing+newLength>maxStorageBytes)throw new StorageCapacityException();
                File.Move(temporary,target,true);
                entry.LastAccessUtc=DateTime.UtcNow;
            }
            finally
            {
                if(File.Exists(temporary))File.Delete(temporary);
            }
        }
    }

    public void RemoveExpired()
    {
        var now=DateTime.UtcNow;
        var expirationCutoff=now-idleLifetime;
        var memoryCutoff=now-memoryIdleLifetime;
        foreach(var item in sessions)
        {
            var path=PathFor(item.Key);
            lock(item.Value.Gate)
            {
                if(!sessions.ContainsKey(item.Key))continue;
                var lastAccess=File.Exists(path)?File.GetLastWriteTimeUtc(path):DateTime.MinValue;
                if(lastAccess<expirationCutoff)
                {
                    sessions.TryRemove(item.Key,out _);
                    if(File.Exists(path))File.Delete(path);
                }
                else if(item.Value.LastAccessUtc<memoryCutoff)
                {
                    sessions.TryRemove(item.Key,out _);
                }
            }
        }

        foreach(var file in Directory.EnumerateFiles(directory,"*.srr_xml"))
        {
            if(File.GetLastWriteTimeUtc(file)<expirationCutoff)File.Delete(file);
        }
    }

    private void EvictIdleMemorySessions()
    {
        var cutoff=DateTime.UtcNow-memoryIdleLifetime;
        foreach(var item in sessions)
        {
            if(item.Value.LastAccessUtc<cutoff&&Monitor.TryEnter(item.Value.Gate))
            {
                try{sessions.TryRemove(item.Key,out _);}
                finally{Monitor.Exit(item.Value.Gate);}
            }
        }
    }

    private string PathFor(Guid id) => Path.Combine(directory,id.ToString("N")+".srr_xml");

    private ConcurrentDictionary<Guid, SessionEntry> LoadSessions(string path, TimeSpan lifetime, int maxActiveSessions)
    {
        Directory.CreateDirectory(path);
        var loaded=new ConcurrentDictionary<Guid, SessionEntry>();
        var files=Directory.EnumerateFiles(path,"*.srr_xml").OrderByDescending(File.GetLastWriteTimeUtc).ToArray();
        foreach(var file in files)
        {
            if(DateTime.UtcNow-File.GetLastWriteTimeUtc(file)>lifetime){File.Delete(file);continue;}
            if(loaded.Count>=maxActiveSessions)continue;
            if(!Guid.TryParseExact(Path.GetFileNameWithoutExtension(file),"N",out var id))continue;
            try
            {
                var sheet=new Spreadsheet(50,26);
                using var stream=File.OpenRead(file);
                SpreadsheetXmlImport.LoadInto(sheet,stream);
                loaded[id]=new SessionEntry(sheet){LastAccessUtc=File.GetLastWriteTimeUtc(file)};
            }
            catch(XmlException){File.Delete(file);}
        }
        return loaded;
    }
}

sealed class SessionCapacityException : Exception;
sealed class StorageCapacityException : Exception;

sealed class SessionCleanupService(SessionStore store) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer=new PeriodicTimer(TimeSpan.FromHours(1));
        while(await timer.WaitForNextTickAsync(stoppingToken))store.RemoveExpired();
    }
}
