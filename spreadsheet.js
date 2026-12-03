const spreadsheetStorageKey = 'spreadsheet-xml';

document.addEventListener('keydown', event => {
  if (event.target?.id === 'formula' && (event.key === 'Enter' || event.key === 'Tab')) {
    event.preventDefault();
  }
}, true);

window.spreadsheet = {
  enableTouchSelection(grid, callback) {
    const holdDelay = 350;
    const moveTolerance = 8;
    const handleAttribute = 'data-touch-selection-handle';
    let gesture;

    function moveHandle(cell) {
      gesture.endCell?.parentElement.removeAttribute(handleAttribute);
      gesture.endCell = cell;
      cell?.parentElement.setAttribute(handleAttribute, '');
    }

    function clearGesture() {
      if (!gesture) return;
      clearTimeout(gesture.holdTimer);
      moveHandle();
      gesture = undefined;
    }

    function selectThrough(cell) {
      if (cell === gesture.endCell) return;
      moveHandle(cell);
      callback.invokeMethodAsync('SelectRangeFromTouch',
        Number(gesture.origin.dataset.r), Number(gesture.origin.dataset.c),
        Number(cell.dataset.r), Number(cell.dataset.c));
    }

    grid.addEventListener('touchstart', event => {
      clearGesture();
      const cell = event.target.closest('.cell');
      if (!cell || event.touches.length !== 1) return;

      const { identifier, clientX, clientY } = event.touches[0];
      gesture = { origin: cell, identifier, clientX, clientY };
      gesture.holdTimer = setTimeout(() => {
        cell.focus({ preventScroll: true });
        selectThrough(cell);
      }, holdDelay);
    }, { passive: true });

    grid.addEventListener('touchmove', event => {
      if (!gesture) return;
      const touch = event.touches[0];
      if (event.touches.length !== 1 || touch.identifier !== gesture.identifier || !event.cancelable) {
        clearGesture();
        return;
      }

      if (!gesture.endCell) {
        // Movement before the hold finishes belongs to native scrolling.
        const distance = Math.hypot(touch.clientX - gesture.clientX, touch.clientY - gesture.clientY);
        if (distance > moveTolerance) clearGesture();
        return;
      }

      event.preventDefault();
      const cell = document.elementFromPoint(touch.clientX, touch.clientY)?.closest('.cell');
      if (cell && grid.contains(cell)) selectThrough(cell);
    }, { passive: false });

    grid.addEventListener('touchend', event => {
      if (gesture?.endCell) event.preventDefault();
      clearGesture();
    }, { passive: false });
    grid.addEventListener('touchcancel', clearGesture);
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
