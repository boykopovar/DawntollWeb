export const normalFloor = .65;
const reducedScale = .45;

export class LowFpsResolution {
  mode = 'adaptive';
  start = null;
  frames = 0;
  fps = null;
  consecutive = 0;

  resetWindow() {
    this.start = null;
    this.fps = null;
    this.frames = 0;
    this.consecutive = 0;
  }

  observe(now, scale, adaptive = true) {
    if (this.start === null) this.start = now;
    else {
      this.frames++;
      const elapsed = now - this.start;
      if (elapsed >= 1000) {
        this.fps = Math.round(this.frames * 10000 / elapsed) / 10;
        if (adaptive) this.update(this.fps, scale);
        this.frames = 0;
        this.start = now;
      }
    }

    if (this.mode === 'adaptive') return null;
    return this.mode === 'reduced' ? reducedScale : normalFloor;
  }

  update(fps, scale) {
    if (this.mode === 'baseline' && fps >= 30) {
      this.mode = 'adaptive';
      this.consecutive = 0;
      return;
    }

    const change = this.mode === 'reverted' ? fps >= 33 : fps < 30;
    this.consecutive = change ? this.consecutive + 1 : 0;
    if (this.consecutive < 2) return;
    this.consecutive = 0;

    switch (this.mode) {
      case 'adaptive': this.mode = scale > normalFloor ? 'baseline' : 'reduced'; break;
      case 'baseline': this.mode = 'reduced'; break;
      case 'reduced': this.mode = 'reverted'; break;
      case 'reverted': this.mode = 'adaptive'; break;
    }
  }
}
