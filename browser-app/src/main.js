import './style.css';

const SESSION_KEY = 'spreadsheet-session-id';
let sessionId = localStorage.getItem(SESSION_KEY);
if(!sessionId){sessionId=crypto.randomUUID();localStorage.setItem(SESSION_KEY,sessionId)}
const API = `http://localhost:5174/api/${sessionId}`;
let sheet = { rows: 50, columns: 26, cells: [] };
let selected = [0, 0];
let selectedCells = new Set(['0,0']);
let dragOrigin = null;
let dragging = false;
let dragged = false;
const app = document.querySelector('#app');
const colName = n => { let s=''; for(n++;n;n=Math.floor((n-1)/26)) s=String.fromCharCode(65+(n-1)%26)+s; return s; };
const cellName = (r,c)=>colName(c)+(r+1);
const normalizeFormulaReferences = text => text.startsWith('=') ? text.replace(/\b([a-z]+\d+)\b/gi, reference => reference.toUpperCase()) : text;
function selectionClasses(r,c){
 const key=`${r},${c}`;if(!selectedCells.has(key))return '';
 if(selectedCells.size===1)return 'selected range-selected';
 const has=(row,column)=>selectedCells.has(`${row},${column}`);
 return `range-selected ${!has(r-1,c)?'range-top ':''}${!has(r+1,c)?'range-bottom ':''}${!has(r,c-1)?'range-left ':''}${!has(r,c+1)?'range-right':''}`;
}
const esc = s => String(s).replace(/[&<>"']/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));
async function request(path, options={}) {
  const response=await fetch(API+path,options);
  if(!response.ok) throw new Error(`Spreadsheet service returned ${response.status}`);
  return response;
}
async function refresh(){sheet=await (await request('/sheet')).json();render();if(document.activeElement===document.body)focusSelectedCell();}
async function setText(text){await request(`/cell/${selected[0]}/${selected[1]}`,{method:'PUT',headers:{'Content-Type':'application/json'},body:JSON.stringify({text})});await refresh();}
function focusSelectedCell(){document.querySelector(`.cell[data-r="${selected[0]}"][data-c="${selected[1]}"]`)?.focus();}
function moveSelection(rowDelta,columnDelta){selected[0]=Math.max(0,Math.min(sheet.rows-1,selected[0]+rowDelta));selected[1]=Math.max(0,Math.min(sheet.columns-1,selected[1]+columnDelta));selectedCells=new Set([`${selected[0]},${selected[1]}`]);render();focusSelectedCell();}
function render(){
 const current=sheet.cells[selected[0]]?.[selected[1]]||{text:'',value:'',color:'#ffffff'};
 app.innerHTML=`<header><div class="brand"><span class="logo">▦</span><div><strong>Spreadsheet</strong><small>C# spreadsheet engine</small></div></div><nav><button id="undo" ${sheet.canUndo?'':'disabled'}>↶ Undo</button><button id="redo" ${sheet.canRedo?'':'disabled'}>↷ Redo</button><label class="color-label" title="Change the background color of the selected cell range"><span>Cell color</span><span class="color-swatch" style="--swatch:${current.color}"><input id="color" type="color" value="${current.color}" aria-label="Choose cell background color"></span></label><button id="open">Open</button><button class="primary" id="save">Save</button><input hidden type="file" id="file" accept=".srr_xml,.xml"></nav></header><section class="formula"><div class="name">${cellName(...selected)}</div><span class="fx">fx</span><input id="formula" value="${esc(current.text)}" placeholder="Enter a value or formula, e.g. =A1+B1"><span class="result">${esc(current.value)}</span></section><main><table><thead><tr><th class="corner"></th>${Array.from({length:sheet.columns},(_,c)=>`<th>${colName(c)}</th>`).join('')}</tr></thead><tbody>${sheet.cells.map((row,r)=>`<tr><th>${r+1}</th>${row.map((cell,c)=>`<td><button class="cell ${selectionClasses(r,c)}" data-r="${r}" data-c="${c}" style="background:${cell.color}">${esc(cell.value)}</button></td>`).join('')}</tr>`).join('')}</tbody></table></main><footer><span id="status">Prototype only. No functionality, availability, or data-retention guarantees; do not use for critical or sensitive data.</span><span>${sheet.rows} rows × ${sheet.columns} columns</span></footer>`;
 document.querySelectorAll('.cell').forEach(b=>{
  const pos=[+b.dataset.r,+b.dataset.c];
  b.onmousedown=()=>{dragging=true;dragged=false;dragOrigin=pos};
  b.onmouseenter=()=>{if(!dragging||!dragOrigin)return;const [r0,c0]=dragOrigin,[r1,c1]=pos;dragged ||= r0!==r1||c0!==c1;selectedCells=new Set();for(let r=Math.min(r0,r1);r<=Math.max(r0,r1);r++)for(let c=Math.min(c0,c1);c<=Math.max(c0,c1);c++)selectedCells.add(`${r},${c}`);document.querySelectorAll('.cell').forEach(cell=>{const r=+cell.dataset.r,c=+cell.dataset.c;cell.className=`cell ${selectionClasses(r,c)}`})};
  b.onclick=()=>{selected=pos;if(!dragged)selectedCells=new Set([`${pos[0]},${pos[1]}`]);render();focusSelectedCell()};
  b.onkeydown=e=>{const directions={ArrowUp:[-1,0],ArrowDown:[1,0],ArrowLeft:[0,-1],ArrowRight:[0,1]};if(directions[e.key]){e.preventDefault();moveSelection(...directions[e.key]);return}if(e.key==='Enter'){e.preventDefault();moveSelection(e.shiftKey?-1:1,0);return}if(e.key==='Tab'){e.preventDefault();if(e.shiftKey){if(selected[1]>0)moveSelection(0,-1);else if(selected[0]>0)moveSelection(-1,sheet.columns-1)}else if(selected[1]<sheet.columns-1)moveSelection(0,1);else if(selected[0]<sheet.rows-1)moveSelection(1,-selected[1]);return}if((e.key.length===1&&!e.ctrlKey&&!e.metaKey&&!e.altKey)||e.key==='Backspace'||e.key==='Delete'||e.key==='F2'){e.preventDefault();const input=document.querySelector('#formula');input.focus();if(e.key==='F2')return;input.value=e.key.length===1?e.key:'';input.dispatchEvent(new Event('input',{bubbles:true}))}};
 });
 document.onmouseup=()=>{dragging=false};
 const formula=document.querySelector('#formula');
 let committedText=current.text;
 formula.oninput=()=>{const normalized=normalizeFormulaReferences(formula.value);if(normalized!==formula.value){const start=formula.selectionStart,end=formula.selectionEnd;formula.value=normalized;formula.setSelectionRange(start,end)}const cell=document.querySelector(`.cell[data-r="${selected[0]}"][data-c="${selected[1]}"]`);if(cell)cell.textContent=formula.value;};
 const commitFormula=async()=>{if(formula.value===committedText)return;try{await setText(formula.value);committedText=formula.value}catch(err){status(err.message)}};
 formula.onblur=commitFormula;
 formula.onkeydown=async e=>{if(e.key!=='Enter'&&e.key!=='Tab')return;e.preventDefault();await commitFormula();if(e.key==='Enter')moveSelection(e.shiftKey?-1:1,0);else if(e.shiftKey){if(selected[1]>0)moveSelection(0,-1);else if(selected[0]>0)moveSelection(-1,sheet.columns-1)}else if(selected[1]<sheet.columns-1)moveSelection(0,1);else if(selected[0]<sheet.rows-1)moveSelection(1,-selected[1])};
 document.querySelector('#undo').onclick=()=>action('/undo'); document.querySelector('#redo').onclick=()=>action('/redo');
 document.querySelector('#color').onchange=async e=>{try{const color=(0xff000000|parseInt(e.target.value.slice(1),16))>>>0;const cells=[...selectedCells].map(key=>{const [row,column]=key.split(',').map(Number);return {row,column}});await request('/color',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({cells,color})});await refresh()}catch(err){status(err.message)}};
 document.querySelector('#save').onclick=save; document.querySelector('#open').onclick=()=>document.querySelector('#file').click(); document.querySelector('#file').onchange=open;
}
function status(message){const el=document.querySelector('#status');if(el)el.textContent=message;}
async function action(path){try{sheet=await(await request(path,{method:'POST'})).json();render()}catch(err){status(err.message)}}
async function save(){try{const response=await request('/save');const url=URL.createObjectURL(await response.blob());const a=document.createElement('a');a.href=url;a.download='spreadsheet.srr_xml';a.click();URL.revokeObjectURL(url)}catch(err){status(err.message)}}
async function open(e){const file=e.target.files[0];if(!file)return;try{sheet=await(await request('/load',{method:'POST',headers:{'Content-Type':'application/xml'},body:file})).json();selected=[0,0];render()}catch(err){status(`Could not open file: ${err.message}`)}e.target.value=''}
refresh().catch(()=>{app.innerHTML='<main class="offline"><h1>Spreadsheet engine is not running</h1><p>Start the C# API with <code>dotnet run --project engine-api/SpreadsheetApi.csproj</code>, then reload this page.</p></main>'});
