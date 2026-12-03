using Cpts321;
using System.Collections.Concurrent;
using System.Xml;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p.WithOrigins("http://localhost:5173").AllowAnyHeader().AllowAnyMethod()));
var dataDirectory = Environment.GetEnvironmentVariable("SPREADSHEET_DATA_DIR")
    ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SpreadsheetBrowser", "sessions");
var idleDays = int.TryParse(Environment.GetEnvironmentVariable("SPREADSHEET_SESSION_IDLE_DAYS"), out var configuredDays) && configuredDays > 0
    ? configuredDays : 30;
var store = new SessionStore(dataDirectory, TimeSpan.FromDays(idleDays));
builder.Services.AddSingleton(store);
builder.Services.AddHostedService<SessionCleanupService>();
var app = builder.Build();
app.UseCors();

var api = app.MapGroup("/api/{sessionId:guid}");
api.MapGet("/sheet", (Guid sessionId) => WithSession(store, sessionId, entry => Results.Ok(State(entry.Sheet))));
api.MapPut("/cell/{row:int}/{column:int}", (Guid sessionId, int row, int column, CellChange change) => WithSession(store, sessionId, entry => { var cell=entry.Sheet.GetCell(row,column); if(cell is null)return Results.NotFound(); entry.Sheet.SetCellText(cell,change.Text ?? ""); return Results.Ok(State(entry.Sheet)); }, persist: true));
api.MapPost("/color", (Guid sessionId, ColorChangeBatch change) => WithSession(store, sessionId, entry => { var cells=change.Cells.Select(c=>entry.Sheet.GetCell(c.Row,c.Column)).ToArray(); if(cells.Length==0||cells.Any(c=>c is null))return Results.BadRequest(); entry.Sheet.SetCellBGColor(cells!,change.Color); return Results.Ok(State(entry.Sheet)); }, persist: true));
api.MapPost("/undo", (Guid sessionId) => WithSession(store, sessionId, entry => { if(entry.Sheet.Undos)entry.Sheet.Undo(); return Results.Ok(State(entry.Sheet)); }, persist: true));
api.MapPost("/redo", (Guid sessionId) => WithSession(store, sessionId, entry => { if(entry.Sheet.Redos)entry.Sheet.Redo(); return Results.Ok(State(entry.Sheet)); }, persist: true));
api.MapGet("/save", (Guid sessionId) => WithSession(store, sessionId, entry => { using var stream=new MemoryStream(); entry.Sheet.SaveXml(stream); return Results.File(stream.ToArray(),"application/xml","spreadsheet.srr_xml"); }));
api.MapPost("/load", async (Guid sessionId, HttpRequest request) => {
    const long maxImportBytes=10*1024*1024;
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
});
app.Run("http://localhost:5174");

static IResult WithSession(SessionStore store, Guid id, Func<SessionEntry, IResult> action, bool persist = false)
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
}

sealed class SessionStore
{
    private readonly string directory;
    private readonly TimeSpan idleLifetime;
    private readonly ConcurrentDictionary<Guid, SessionEntry> sessions;

    public SessionStore(string directory, TimeSpan idleLifetime)
    {
        this.directory=directory;
        this.idleLifetime=idleLifetime;
        this.sessions=LoadSessions(directory,idleLifetime);
    }

    public SessionEntry Get(Guid id) => sessions.GetOrAdd(id, _ => new SessionEntry(new Spreadsheet(50, 26)));

    public void Touch(Guid id, SessionEntry entry)
    {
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
        Directory.CreateDirectory(directory);
        var target=PathFor(id);
        var temporary=target+".tmp";
        using(var stream=new FileStream(temporary,FileMode.Create,FileAccess.Write,FileShare.None)) entry.Sheet.SaveXml(stream);
        File.Move(temporary,target,true);
    }

    public void RemoveExpired()
    {
        var cutoff=DateTime.UtcNow-idleLifetime;
        foreach(var item in sessions)
        {
            var path=PathFor(item.Key);
            lock(item.Value.Gate)
            {
                if(!sessions.ContainsKey(item.Key))continue;
                var lastAccess=File.Exists(path)?File.GetLastWriteTimeUtc(path):DateTime.MinValue;
                if(lastAccess<cutoff)
                {
                    sessions.TryRemove(item.Key,out _);
                    if(File.Exists(path))File.Delete(path);
                }
            }
        }
    }

    private string PathFor(Guid id) => Path.Combine(directory,id.ToString("N")+".srr_xml");

    private ConcurrentDictionary<Guid, SessionEntry> LoadSessions(string path, TimeSpan lifetime)
    {
        Directory.CreateDirectory(path);
        var loaded=new ConcurrentDictionary<Guid, SessionEntry>();
        foreach(var file in Directory.EnumerateFiles(path,"*.srr_xml"))
        {
            if(DateTime.UtcNow-File.GetLastWriteTimeUtc(file)>lifetime){File.Delete(file);continue;}
            if(!Guid.TryParseExact(Path.GetFileNameWithoutExtension(file),"N",out var id))continue;
            try
            {
                var sheet=new Spreadsheet(50,26);
                using var stream=File.OpenRead(file);
                SpreadsheetXmlImport.LoadInto(sheet,stream);
                loaded[id]=new SessionEntry(sheet);
            }
            catch(XmlException){File.Delete(file);}
        }
        return loaded;
    }
}

sealed class SessionCleanupService(SessionStore store) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer=new PeriodicTimer(TimeSpan.FromHours(1));
        while(await timer.WaitForNextTickAsync(stoppingToken))store.RemoveExpired();
    }
}
