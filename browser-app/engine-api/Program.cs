using Cpts321;
using System.Text;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p.WithOrigins("http://localhost:5173").AllowAnyHeader().AllowAnyMethod()));
var app = builder.Build();
app.UseCors();
var sheet = new Spreadsheet(50, 26);
app.MapGet("/api/sheet", () => State(sheet));
app.MapPut("/api/cell/{row:int}/{column:int}", (int row, int column, CellChange change) => { var cell=sheet.GetCell(row,column); if(cell is null)return Results.NotFound(); sheet.SetCellText(cell,change.Text ?? ""); return Results.Ok(State(sheet)); });
app.MapPut("/api/color/{row:int}/{column:int}", (int row, int column, ColorChange change) => { var cell=sheet.GetCell(row,column); if(cell is null)return Results.NotFound(); sheet.SetCellBGColor(cell,change.Color); return Results.Ok(State(sheet)); });
app.MapPost("/api/undo", () => { if(sheet.Undos)sheet.Undo(); return Results.Ok(State(sheet)); });
app.MapPost("/api/redo", () => { if(sheet.Redos)sheet.Redo(); return Results.Ok(State(sheet)); });
app.MapGet("/api/save", () => { using var stream=new MemoryStream(); sheet.SaveXml(stream); return Results.File(stream.ToArray(),"application/xml","spreadsheet.srr_xml"); });
app.MapPost("/api/load", async (HttpRequest request) => { using var stream=new MemoryStream(); await request.Body.CopyToAsync(stream); stream.Position=0; sheet.LoadXml(stream); return Results.Ok(State(sheet)); });
app.Run("http://localhost:5174");

static object State(Spreadsheet sheet) => new { rows=sheet.RowCount, columns=sheet.ColumnCount, canUndo=sheet.Undos, canRedo=sheet.Redos, cells=Enumerable.Range(0,sheet.RowCount).Select(r=>Enumerable.Range(0,sheet.ColumnCount).Select(c=>{var x=sheet.GetCell(r,c);return new {text=x.Text??"",value=x.Value??"",color="#"+(x.BGColor&0xffffff).ToString("x6")};})) };
record CellChange(string? Text);
record ColorChange(uint Color);
