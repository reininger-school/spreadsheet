import './style.css';

const SESSION_KEY = 'spreadsheet-session-id';
const API_ROOT = 'http://localhost:5174/api';
const app = document.querySelector('#app');

const sessionId = getSessionId();
const API = `${API_ROOT}/${sessionId}`;

let sheet = { rows: 50, columns: 26, cells: [] };
let activeCell = [0, 0];
let selectedCells = new Set(['0,0']);
let dragOrigin = null;
let dragging = false;
let dragged = false;

function getSessionId() {
  let id = localStorage.getItem(SESSION_KEY);
  if (!id) {
    id = crypto.randomUUID();
    localStorage.setItem(SESSION_KEY, id);
  }
  return id;
}

function columnName(index) {
  let name = '';
  for (let value = index + 1; value; value = Math.floor((value - 1) / 26)) {
    name = String.fromCharCode(65 + ((value - 1) % 26)) + name;
  }
  return name;
}

function cellName([row, column]) {
  return `${columnName(column)}${row + 1}`;
}

function normalizeFormulaReferences(text) {
  return text.startsWith('=')
    ? text.replace(/\b([a-z]+\d+)\b/gi, reference => reference.toUpperCase())
    : text;
}

function escapeHtml(value) {
  return String(value).replace(/[&<>"']/g, character => ({
    '&': '&amp;',
    '<': '&lt;',
    '>': '&gt;',
    '"': '&quot;',
    "'": '&#39;',
  })[character]);
}

function selectionClasses(row, column) {
  const key = `${row},${column}`;
  if (!selectedCells.has(key)) return '';
  if (selectedCells.size === 1) return 'selected range-selected';

  const contains = (r, c) => selectedCells.has(`${r},${c}`);
  return [
    'range-selected',
    !contains(row - 1, column) && 'range-top',
    !contains(row + 1, column) && 'range-bottom',
    !contains(row, column - 1) && 'range-left',
    !contains(row, column + 1) && 'range-right',
  ].filter(Boolean).join(' ');
}

async function request(path, options = {}) {
  const response = await fetch(`${API}${path}`, options);
  if (!response.ok) {
    throw new Error(`Spreadsheet service returned ${response.status}`);
  }
  return response;
}

async function refresh() {
  sheet = await (await request('/sheet')).json();
  render();
  if (document.activeElement === document.body) focusActiveCell();
}

async function setText(text, targetCell) {
  const [row, column] = targetCell;
  const response = await request(`/cell/${row}/${column}`, {
    method: 'PUT',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ text }),
  });
  sheet = await response.json();
  updateGridFromSheet();
}

function focusActiveCell() {
  document.querySelector(`.cell[data-r="${activeCell[0]}"][data-c="${activeCell[1]}"]`)?.focus();
}

function updateGridFromSheet() {
  const formulaIsFocused = document.activeElement === document.querySelector('#formula');
  sheet.cells.forEach((row, rowIndex) => row.forEach((cell, columnIndex) => {
    const button = document.querySelector(`.cell[data-r="${rowIndex}"][data-c="${columnIndex}"]`);
    if (button && !(formulaIsFocused && rowIndex === activeCell[0] && columnIndex === activeCell[1])) {
      button.textContent = cell.value;
      button.style.background = cell.color;
    }
  }));

  document.querySelector('#undo').disabled = !sheet.canUndo;
  document.querySelector('#redo').disabled = !sheet.canRedo;
  if (!formulaIsFocused) {
    const current = sheet.cells[activeCell[0]][activeCell[1]];
    document.querySelector('.name').textContent = cellName(activeCell);
    document.querySelector('#formula').value = current.text;
    document.querySelector('.result').textContent = current.value;
    document.querySelector('.color-swatch').style.setProperty('--swatch', current.color);
    document.querySelector('#color').value = current.color;
  }
}

function moveSelection(rowDelta, columnDelta) {
  activeCell[0] = Math.max(0, Math.min(sheet.rows - 1, activeCell[0] + rowDelta));
  activeCell[1] = Math.max(0, Math.min(sheet.columns - 1, activeCell[1] + columnDelta));
  selectedCells = new Set([activeCell.join(',')]);
  render();
  focusActiveCell();
}

function render() {
  const [activeRow, activeColumn] = activeCell;
  const current = sheet.cells[activeRow]?.[activeColumn] ?? {
    text: '', value: '', color: '#ffffff',
  };

  app.innerHTML = `
    <header>
      <div class="brand">
        <span class="logo">▦</span>
        <div><strong>Spreadsheet</strong><small>C# spreadsheet engine</small></div>
      </div>
      <nav>
        <button id="undo" ${sheet.canUndo ? '' : 'disabled'}>↶ Undo</button>
        <button id="redo" ${sheet.canRedo ? '' : 'disabled'}>↷ Redo</button>
        <label class="color-label" title="Change the background color of the selected cell range">
          <span>Cell color</span>
          <span class="color-swatch" style="--swatch:${current.color}">
            <input id="color" type="color" value="${current.color}" aria-label="Choose cell background color">
          </span>
        </label>
        <button id="open">Open</button>
        <button class="primary" id="save">Save</button>
        <input hidden type="file" id="file" accept=".srr_xml,.xml">
      </nav>
    </header>
    <section class="formula">
      <div class="name">${cellName(activeCell)}</div>
      <span class="fx">fx</span>
      <input id="formula" value="${escapeHtml(current.text)}" placeholder="Enter a value or formula, e.g. =A1+B1">
      <span class="result">${escapeHtml(current.value)}</span>
    </section>
    <main>
      <table>
        <thead><tr><th class="corner"></th>${Array.from({ length: sheet.columns }, (_, column) => `<th>${columnName(column)}</th>`).join('')}</tr></thead>
        <tbody>${sheet.cells.map((row, rowIndex) => `
          <tr><th>${rowIndex + 1}</th>${row.map((cell, columnIndex) => `
            <td><button class="cell ${selectionClasses(rowIndex, columnIndex)}" data-r="${rowIndex}" data-c="${columnIndex}" style="background:${cell.color}">${escapeHtml(cell.value)}</button></td>
          `).join('')}</tr>
        `).join('')}</tbody>
      </table>
    </main>
    <footer>
      <span id="status">Prototype only. No functionality, availability, or data-retention guarantees; do not use for critical or sensitive data.</span>
      <span>${sheet.rows} rows × ${sheet.columns} columns</span>
    </footer>`;

  bindCellEvents();
  bindFormulaEvents(current.text);
  bindToolbarEvents();
}

function bindCellEvents() {
  document.querySelectorAll('.cell').forEach(cell => {
    const position = [+cell.dataset.r, +cell.dataset.c];
    cell.onmousedown = () => {
      dragging = true;
      dragged = false;
      dragOrigin = position;
    };
    cell.onmouseenter = () => extendSelection(position);
    cell.onclick = () => {
      activeCell = position;
      if (!dragged) selectedCells = new Set([position.join(',')]);
      render();
      focusActiveCell();
    };
    cell.onkeydown = handleCellKeydown;
  });
  document.onmouseup = () => { dragging = false; };
}

function extendSelection([row, column]) {
  if (!dragging || !dragOrigin) return;
  const [originRow, originColumn] = dragOrigin;
  dragged ||= originRow !== row || originColumn !== column;
  selectedCells.clear();

  for (let r = Math.min(originRow, row); r <= Math.max(originRow, row); r++) {
    for (let c = Math.min(originColumn, column); c <= Math.max(originColumn, column); c++) {
      selectedCells.add(`${r},${c}`);
    }
  }

  document.querySelectorAll('.cell').forEach(cell => {
    const r = +cell.dataset.r;
    const c = +cell.dataset.c;
    cell.className = `cell ${selectionClasses(r, c)}`;
  });
}

function handleCellKeydown(event) {
  const directions = {
    ArrowUp: [-1, 0], ArrowDown: [1, 0],
    ArrowLeft: [0, -1], ArrowRight: [0, 1],
  };
  if (directions[event.key]) {
    event.preventDefault();
    moveSelection(...directions[event.key]);
    return;
  }
  if (event.key === 'Enter') {
    event.preventDefault();
    moveSelection(event.shiftKey ? -1 : 1, 0);
    return;
  }
  if (event.key === 'Tab') {
    event.preventDefault();
    moveTab(event.shiftKey ? -1 : 1);
    return;
  }
  if ((event.key.length === 1 && !event.ctrlKey && !event.metaKey && !event.altKey)
    || event.key === 'Backspace' || event.key === 'Delete' || event.key === 'F2') {
    event.preventDefault();
    startFormulaEdit(event.key);
  }
}

function moveTab(direction) {
  if (direction > 0) {
    if (activeCell[1] < sheet.columns - 1) moveSelection(0, 1);
    else if (activeCell[0] < sheet.rows - 1) moveSelection(1, -activeCell[1]);
  } else if (activeCell[1] > 0) {
    moveSelection(0, -1);
  } else if (activeCell[0] > 0) {
    moveSelection(-1, sheet.columns - 1);
  }
}

function startFormulaEdit(key) {
  const formula = document.querySelector('#formula');
  formula.focus();
  if (key === 'F2') return;
  formula.value = key.length === 1 ? key : '';
  formula.dispatchEvent(new Event('input', { bubbles: true }));
}

function bindFormulaEvents(originalText) {
  const formula = document.querySelector('#formula');
  const targetCell = [...activeCell];
  let committedText = originalText;
  let commitInFlight = null;

  formula.oninput = () => {
    const normalized = normalizeFormulaReferences(formula.value);
    if (normalized !== formula.value) {
      const { selectionStart, selectionEnd } = formula;
      formula.value = normalized;
      formula.setSelectionRange(selectionStart, selectionEnd);
    }
    const cell = document.querySelector(`.cell[data-r="${activeCell[0]}"][data-c="${activeCell[1]}"]`);
    if (cell) cell.textContent = formula.value;
  };

  const commitFormula = async () => {
    if (formula.value === committedText) return;
    if (commitInFlight) return commitInFlight;

    const text = formula.value;
    const previousText = committedText;
    committedText = text;
    commitInFlight = setText(text, targetCell).catch(error => {
      committedText = previousText;
      setStatus(error.message);
    }).finally(() => { commitInFlight = null; });
    return commitInFlight;
  };

  formula.onblur = commitFormula;
  formula.onkeydown = async event => {
    if (event.key !== 'Enter' && event.key !== 'Tab') return;
    event.preventDefault();
    await commitFormula();
    if (event.key === 'Enter') moveSelection(event.shiftKey ? -1 : 1, 0);
    else moveTab(event.shiftKey ? -1 : 1);
  };
}

function bindToolbarEvents() {
  document.querySelector('#undo').onclick = () => runAction('/undo');
  document.querySelector('#redo').onclick = () => runAction('/redo');
  document.querySelector('#color').onchange = applyColor;
  document.querySelector('#save').onclick = saveSheet;
  document.querySelector('#open').onclick = () => document.querySelector('#file').click();
  document.querySelector('#file').onchange = loadSheet;
}

async function applyColor(event) {
  const color = (0xff000000 | parseInt(event.target.value.slice(1), 16)) >>> 0;
  const cells = [...selectedCells].map(key => {
    const [row, column] = key.split(',').map(Number);
    return { row, column };
  });
  try {
    await request('/color', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ cells, color }),
    });
    await refresh();
  } catch (error) {
    setStatus(error.message);
  }
}

function setStatus(message) {
  const status = document.querySelector('#status');
  if (status) status.textContent = message;
}

async function runAction(path) {
  try {
    sheet = await (await request(path, { method: 'POST' })).json();
    render();
  } catch (error) {
    setStatus(error.message);
  }
}

async function saveSheet() {
  try {
    const response = await request('/save');
    const url = URL.createObjectURL(await response.blob());
    const link = document.createElement('a');
    link.href = url;
    link.download = 'spreadsheet.srr_xml';
    link.click();
    URL.revokeObjectURL(url);
  } catch (error) {
    setStatus(error.message);
  }
}

async function loadSheet(event) {
  const file = event.target.files[0];
  if (!file) return;
  try {
    sheet = await (await request('/load', {
      method: 'POST',
      headers: { 'Content-Type': 'application/xml' },
      body: file,
    })).json();
    activeCell = [0, 0];
    selectedCells = new Set(['0,0']);
    render();
    focusActiveCell();
  } catch (error) {
    setStatus(`Could not open file: ${error.message}`);
  }
  event.target.value = '';
}

refresh().catch(() => {
  app.innerHTML = '<main class="offline"><h1>Spreadsheet engine is not running</h1><p>Start the C# API with <code>dotnet run --project engine-api/SpreadsheetApi.csproj</code>, then reload this page.</p></main>';
});
