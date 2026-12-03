const spreadsheetStorageKey = 'spreadsheet-xml';

document.addEventListener('keydown', event => {
  if (event.target?.id === 'formula' && (event.key === 'Enter' || event.key === 'Tab')) {
    event.preventDefault();
  }
}, true);

window.spreadsheet = {
  focusCell(row, column) {
    document.querySelector(`.cell[data-r="${row}"][data-c="${column}"]`)?.focus();
  },
  focusFormula() {
    document.querySelector('#formula')?.focus();
  },
  loadLocal() {
    return localStorage.getItem(spreadsheetStorageKey);
  },
  saveLocal(xml) {
    localStorage.setItem(spreadsheetStorageKey, xml);
  },
  download(filename, content) {
    const url = URL.createObjectURL(new Blob([content], { type: 'application/xml' }));
    const link = document.createElement('a');
    link.href = url;
    link.download = filename;
    link.click();
    URL.revokeObjectURL(url);
  },
};
