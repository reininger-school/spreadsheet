const spreadsheetStorageKey = 'spreadsheet-xml';

document.addEventListener('keydown', event => {
  if (event.target?.id === 'formula' && (event.key === 'Enter' || event.key === 'Tab')) {
    event.preventDefault();
  }
}, true);

window.spreadsheet = {
  enableTouchSelection(containerSelector, callback) {
    const container = document.querySelector(containerSelector);
    if (!container) return;

    const holdDelay = 350;
    const moveTolerance = 8;
    let gesture;
    let holdTimer;

    function clearGesture() {
      clearTimeout(holdTimer);
      gesture?.lastCell?.parentElement?.removeAttribute('data-touch-selection-handle');
      gesture = undefined;
    }

    function selectThrough(cell) {
      if (cell === gesture.lastCell) return;
      gesture.lastCell?.parentElement?.removeAttribute('data-touch-selection-handle');
      gesture.lastCell = cell;
      cell.parentElement.setAttribute('data-touch-selection-handle', '');
      callback.invokeMethodAsync('SelectRangeFromTouch',
        Number(gesture.origin.dataset.r), Number(gesture.origin.dataset.c),
        Number(cell.dataset.r), Number(cell.dataset.c));
    }

    container.addEventListener('touchstart', event => {
      clearGesture();
      const cell = event.target.closest('.cell');
      if (!cell || event.touches.length !== 1) return;

      const { identifier, clientX, clientY } = event.touches[0];
      gesture = { origin: cell, identifier, clientX, clientY, selecting: false };
      holdTimer = setTimeout(() => {
        gesture.selecting = true;
        cell.focus({ preventScroll: true });
        selectThrough(cell);
      }, holdDelay);
    }, { passive: true });

    container.addEventListener('touchmove', event => {
      if (!gesture) return;
      const touch = event.touches[0];
      if (event.touches.length !== 1 || touch.identifier !== gesture.identifier || !event.cancelable) {
        clearGesture();
        return;
      }

      if (!gesture.selecting) {
        const distance = Math.hypot(touch.clientX - gesture.clientX, touch.clientY - gesture.clientY);
        if (distance > moveTolerance) clearGesture();
        return;
      }

      event.preventDefault();
      const cell = document.elementFromPoint(touch.clientX, touch.clientY)?.closest('.cell');
      if (cell && container.contains(cell)) selectThrough(cell);
    }, { passive: false });

    container.addEventListener('touchend', event => {
      if (gesture?.selecting) event.preventDefault();
      clearGesture();
    }, { passive: false });
    container.addEventListener('touchcancel', clearGesture);
  },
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
