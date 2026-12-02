using Cpts321;
using System.Collections.Concurrent;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p.WithOrigins("http://localhost:5173").AllowAnyHeader().AllowAnyMethod()));
var app = builder.Build();
app.UseCors();
var sessions = new ConcurrentDictionary<Guid, Spreadsheet>();
var api = app.MapGroup("/api/{sessionId:guid}");
api.MapGet("/sheet", (Guid sessionId) => State(GetSheet(sessions, sessionId)));
api.MapPut("/cell/{row:int}/{column:int}", (Guid sessionId, int row, int column, CellChange change) => { var sheet=GetSheet(sessions,sessionId); var cell=sheet.GetCell(row,column); if(cell is null)return Results.NotFound(); sheet.SetCellText(cell,change.Text ?? ""); return Results.Ok(State(sheet)); });
api.MapPut("/color/{row:int}/{column:int}", (Guid sessionId, int row, int column, ColorChange change) => { var sheet=GetSheet(sessions,sessionId); var cell=sheet.GetCell(row,column); if(cell is null)return Results.NotFound(); sheet.SetCellBGColor(cell,change.Color); return Results.Ok(State(sheet)); });
api.MapPost("/undo", (Guid sessionId) => { var sheet=GetSheet(sessions,sessionId); if(sheet.Undos)sheet.Undo(); return Results.Ok(State(sheet)); });
api.MapPost("/redo", (Guid sessionId) => { var sheet=GetSheet(sessions,sessionId); if(sheet.Redos)sheet.Redo(); return Results.Ok(State(sheet)); });
api.MapGet("/save", (Guid sessionId) => { var sheet=GetSheet(sessions,sessionId); using var stream=new MemoryStream(); sheet.SaveXml(stream); return Results.File(stream.ToArray(),"application/xml","spreadsheet.srr_xml"); });
api.MapPost("/load", async (Guid sessionId, HttpRequest request) => { var sheet=GetSheet(sessions,sessionId); using var stream=new MemoryStream(); await request.Body.CopyToAsync(stream); stream.Position=0; sheet.LoadXml(stream); return Results.Ok(State(sheet)); });
app.Run("http://localhost:5174");

static object State(Spreadsheet sheet) => new { rows=sheet.RowCount, columns=sheet.ColumnCount, canUndo=sheet.Undos, canRedo=sheet.Redos, cells=Enumerable.Range(0,sheet.RowCount).Select(r=>Enumerable.Range(0,sheet.ColumnCount).Select(c=>{var x=sheet.GetCell(r,c);return new {text=x.Text??"",value=x.Value??"",color="#"+(x.BGColor&0xffffff).ToString("x6")};})) };
static Spreadsheet GetSheet(ConcurrentDictionary<Guid, Spreadsheet> sessions, Guid sessionId) => sessions.GetOrAdd(sessionId, _ => new Spreadsheet(50, 26));
record CellChange(string? Text);
record ColorChange(uint Color);
