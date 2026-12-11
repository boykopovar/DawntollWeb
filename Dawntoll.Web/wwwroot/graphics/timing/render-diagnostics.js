const key = 'dawntoll:render-diagnostics';
let enabled = true;
try { enabled = localStorage.getItem(key) !== 'off'; } catch {}

document.addEventListener('change', event => {
  if (!event.target.matches('.diagnostics-toggle input')) return;
  enabled = event.target.checked;
  try { localStorage.setItem(key, enabled ? 'on' : 'off'); } catch {}
  for (const input of document.querySelectorAll('.diagnostics-toggle input')) input.checked = enabled;
  for (const output of document.querySelectorAll('.render-stats')) output.hidden = !enabled || !output.textContent;
});

export function renderDiagnostics(root) {
  const output = root.querySelector('.render-stats');
  root.querySelector('.diagnostics-toggle input').checked = enabled;
  let lastFps, lastWidth, lastHeight;

  return {
    update(fps, width, height, gl) {
      if (!enabled || fps === null) return;
      const rounded = Math.round(fps);
      if (rounded === lastFps && width === lastWidth && height === lastHeight) return;
      lastFps = rounded;
      lastWidth = width;
      lastHeight = height;
      output.textContent = `${rounded} FPS · ${gl.drawingBufferWidth}×${gl.drawingBufferHeight} · v${output.dataset.version}`;
      output.hidden = false;
    },
    dispose() {
      output.hidden = true;
      output.textContent = '';
    }
  };
}
