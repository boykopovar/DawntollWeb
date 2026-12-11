import { displayCadence } from '../timing/display-cadence.js';
import { LowFpsResolution, normalFloor } from '../timing/low-fps-resolution.js';

export function frameBudget(gl, preview) {
  const timer = preview ? null : gl.getExtension('EXT_disjoint_timer_query_webgl2');
  const samples = [];
  const lowFps = new LowFpsResolution();
  const reset = () => lowFps.resetWindow();
  document.addEventListener('visibilitychange', reset);
  let scale = 1, frame = 0, pending = null, recording = false;

  function adjust() {
    const budgetMs=displayCadence.frameMs-2;
    samples.sort((a, b) => a - b);
    const cost = samples[2];
    samples.length = 0;
    if (cost > budgetMs * 1.05) {
      scale = Math.max(normalFloor, Math.floor(20 * scale * Math.sqrt(budgetMs / cost)) / 20);
    } else if (scale < 1 && cost * ((scale + .05) / scale) ** 2 < budgetMs * .85) {
      scale = Math.min(1, scale + .05);
    }
  }

  return {
    get fps() { return lowFps.fps; },
    begin(now = performance.now()) {
      if (document.hidden) return scale;
      const fixed = lowFps.observe(now, scale, !preview);
      if (preview) return scale;
      if (fixed !== null) {
        scale = fixed;
        samples.length = 0;
        if (pending) gl.deleteQuery(pending);
        pending = null;
        return scale;
      }
      if (!timer) return scale;
      if (pending && gl.getQueryParameter(pending, gl.QUERY_RESULT_AVAILABLE)) {
        if (gl.getParameter(timer.GPU_DISJOINT_EXT)) samples.length = 0;
        else samples.push(gl.getQueryParameter(pending, gl.QUERY_RESULT) / 1e6);
        gl.deleteQuery(pending);
        pending = null;
        if (samples.length === 5) adjust();
      }
      if (++frame % 8 === 0 && !pending && !gl.getQuery(timer.TIME_ELAPSED_EXT, gl.CURRENT_QUERY)) {
        pending = gl.createQuery();
        gl.beginQuery(timer.TIME_ELAPSED_EXT, pending);
        recording = true;
      }
      return scale;
    },
    end() {
      if (!recording) return;
      gl.endQuery(timer.TIME_ELAPSED_EXT);
      recording = false;
    },
    dispose() {
      document.removeEventListener('visibilitychange', reset);
      if (pending) gl.deleteQuery(pending);
    }
  };
}
