// Synthesized sound: punches, bell, crowd, plus an optional announcer via speech synthesis.
export class Audio {
  constructor() {
    this.ctx = null;
    this.volume = 0.8;
    this.voice = true;
    this.crowdLevel = 0.15;
    this.ready = false;
  }

  init() {
    if (this.ctx) { if (this.ctx.state === 'suspended') this.ctx.resume(); return; }
    const AC = window.AudioContext || window.webkitAudioContext;
    if (!AC) return;
    this.ctx = new AC();
    const c = this.ctx;
    this.master = c.createGain(); this.master.gain.value = this.volume;
    const comp = c.createDynamicsCompressor();
    comp.threshold.value = -14; comp.ratio.value = 4;
    this.master.connect(comp); comp.connect(c.destination);
    // noise buffers
    this.noise = c.createBuffer(1, c.sampleRate * 2, c.sampleRate);
    const d = this.noise.getChannelData(0);
    let b0 = 0, b1 = 0, b2 = 0;
    for (let i = 0; i < d.length; i++) {
      const w = Math.random() * 2 - 1;
      b0 = 0.99765 * b0 + w * 0.099046; b1 = 0.963 * b1 + w * 0.2965164; b2 = 0.57 * b2 + w * 1.0526913;
      d[i] = (b0 + b1 + b2 + w * 0.1848) * 0.18;
    }
    this.white = c.createBuffer(1, c.sampleRate, c.sampleRate);
    const wd = this.white.getChannelData(0);
    for (let i = 0; i < wd.length; i++) wd[i] = Math.random() * 2 - 1;
    this.startCrowd();
    this.ready = true;
  }

  setVolume(v) { this.volume = v; if (this.master) this.master.gain.value = v; }

  startCrowd() {
    const c = this.ctx;
    const src = c.createBufferSource(); src.buffer = this.noise; src.loop = true;
    const bp = c.createBiquadFilter(); bp.type = 'bandpass'; bp.frequency.value = 650; bp.Q.value = 0.6;
    const g = c.createGain(); g.gain.value = 0.0;
    src.connect(bp); bp.connect(g); g.connect(this.master);
    src.start();
    // second, brighter layer for cheering
    const src2 = c.createBufferSource(); src2.buffer = this.noise; src2.loop = true; src2.playbackRate.value = 1.37;
    const bp2 = c.createBiquadFilter(); bp2.type = 'bandpass'; bp2.frequency.value = 1500; bp2.Q.value = 0.9;
    const g2 = c.createGain(); g2.gain.value = 0;
    src2.connect(bp2); bp2.connect(g2); g2.connect(this.master);
    src2.start();
    this.crowdGain = g; this.cheerGain = g2;
  }

  setCrowd(excite) {
    if (!this.ctx) return;
    const t = this.ctx.currentTime;
    this.crowdGain.gain.setTargetAtTime(0.25 + excite * 0.35, t, 0.4);
    this.cheerGain.gain.setTargetAtTime(Math.max(0, excite - 0.3) * 0.5, t, 0.25);
  }

  noiseHit(t, dur, freq, q, gain, type = 'lowpass', buf = null) {
    const c = this.ctx;
    const s = c.createBufferSource(); s.buffer = buf || this.white;
    const f = c.createBiquadFilter(); f.type = type; f.frequency.value = freq; f.Q.value = q;
    const g = c.createGain();
    g.gain.setValueAtTime(0.0001, t);
    g.gain.exponentialRampToValueAtTime(gain, t + 0.004);
    g.gain.exponentialRampToValueAtTime(0.0001, t + dur);
    s.connect(f); f.connect(g); g.connect(this.master);
    s.start(t, Math.random() * 0.5); s.stop(t + dur + 0.05);
  }

  thump(t, f0, f1, dur, gain) {
    const c = this.ctx;
    const o = c.createOscillator(); o.type = 'sine';
    o.frequency.setValueAtTime(f0, t);
    o.frequency.exponentialRampToValueAtTime(f1, t + dur);
    const g = c.createGain();
    g.gain.setValueAtTime(0.0001, t);
    g.gain.exponentialRampToValueAtTime(gain, t + 0.006);
    g.gain.exponentialRampToValueAtTime(0.0001, t + dur);
    o.connect(g); g.connect(this.master);
    o.start(t); o.stop(t + dur + 0.05);
  }

  punch(intensity, body, blocked) {
    if (!this.ctx) return;
    const t = this.ctx.currentTime;
    const k = Math.min(1.5, intensity);
    if (blocked) {
      this.noiseHit(t, 0.09, 900, 0.8, 0.35 + k * 0.15);
      this.thump(t, 140, 70, 0.08, 0.25);
      return;
    }
    if (body) {
      this.thump(t, 110, 45, 0.2, 0.55 + k * 0.3);
      this.noiseHit(t, 0.12, 700, 0.7, 0.45 + k * 0.25);
    } else {
      this.thump(t, 150, 55, 0.14, 0.4 + k * 0.3);
      this.noiseHit(t, 0.1, 1800 + k * 1500, 0.9, 0.55 + k * 0.35);
      this.noiseHit(t, 0.035, 3500, 1.2, 0.35 + k * 0.2, 'highpass');
    }
  }

  whiff(power) {
    if (!this.ctx) return;
    const c = this.ctx, t = c.currentTime;
    const s = c.createBufferSource(); s.buffer = this.white;
    const f = c.createBiquadFilter(); f.type = 'bandpass'; f.Q.value = 2.5;
    f.frequency.setValueAtTime(600, t); f.frequency.exponentialRampToValueAtTime(2400, t + 0.12);
    const g = c.createGain();
    g.gain.setValueAtTime(0.0001, t); g.gain.exponentialRampToValueAtTime(0.12 + power * 0.08, t + 0.04); g.gain.exponentialRampToValueAtTime(0.0001, t + 0.16);
    s.connect(f); f.connect(g); g.connect(this.master);
    s.start(t, Math.random() * 0.5); s.stop(t + 0.2);
  }

  // metal / wood weapon impacts
  weapon(kind, k = 1) {
    if (!this.ctx) return;
    const c = this.ctx, t = c.currentTime;
    k = Math.min(1.6, k);
    this.thump(t, 120, 40, 0.25, 0.6 + k * 0.3);
    this.noiseHit(t, 0.14, 900 + k * 600, 0.7, 0.6 + k * 0.3);
    if (kind === 'chair' || kind === 'pipe' || kind === 'hammer') {
      for (const [f, a] of [[kind === 'chair' ? 410 : 760, 0.25], [kind === 'chair' ? 1130 : 1910, 0.14], [2870, 0.07]]) {
        const o = c.createOscillator(); o.type = 'triangle'; o.frequency.value = f * (0.95 + Math.random() * 0.1);
        const g = c.createGain(); g.gain.setValueAtTime(0.0001, t); g.gain.exponentialRampToValueAtTime(a * (0.6 + k * 0.4), t + 0.004); g.gain.exponentialRampToValueAtTime(0.0001, t + (kind === 'chair' ? 0.35 : 0.8));
        o.connect(g); g.connect(this.master); o.start(t); o.stop(t + 1);
      }
    } else {
      this.noiseHit(t, 0.05, 2500, 2, 0.4, 'bandpass');
    }
  }

  clang(k = 0.6) { this.weapon('pipe', k); }

  crash(k = 1) {
    if (!this.ctx) return;
    const t = this.ctx.currentTime;
    this.thump(t, 90, 30, 0.4, 0.9 * k);
    for (let i = 0; i < 6; i++) this.noiseHit(t + i * 0.03 + Math.random() * 0.03, 0.12, 600 + Math.random() * 2500, 0.8, 0.5 * k);
  }

  thudRope() {
    if (!this.ctx) return;
    const t = this.ctx.currentTime;
    this.thump(t, 70, 45, 0.3, 0.5);
    this.noiseHit(t, 0.2, 300, 0.6, 0.3);
  }

  bell(times = 1) {
    if (!this.ctx) return;
    const c = this.ctx;
    for (let k = 0; k < times; k++) {
      const t = c.currentTime + k * 0.42;
      for (const [mul, amp] of [[1, 0.35], [2.32, 0.2], [3.95, 0.12], [5.4, 0.06]]) {
        const o = c.createOscillator(); o.type = 'sine'; o.frequency.value = 820 * mul;
        const g = c.createGain();
        g.gain.setValueAtTime(0.0001, t);
        g.gain.exponentialRampToValueAtTime(amp, t + 0.005);
        g.gain.exponentialRampToValueAtTime(0.0001, t + 1.8 / mul + 0.4);
        o.connect(g); g.connect(this.master);
        o.start(t); o.stop(t + 2.5);
      }
    }
  }

  tick() {
    if (!this.ctx) return;
    const t = this.ctx.currentTime;
    this.noiseHit(t, 0.05, 2500, 3, 0.3, 'bandpass');
  }

  roar(amount = 1) {
    if (!this.ctx) return;
    const c = this.ctx, t = c.currentTime;
    const s = c.createBufferSource(); s.buffer = this.noise; s.loop = true;
    const f = c.createBiquadFilter(); f.type = 'bandpass'; f.frequency.value = 1100; f.Q.value = 0.5;
    const g = c.createGain();
    g.gain.setValueAtTime(0.0001, t);
    g.gain.exponentialRampToValueAtTime(0.6 * amount, t + 0.3);
    g.gain.exponentialRampToValueAtTime(0.0001, t + 3.5);
    s.connect(f); f.connect(g); g.connect(this.master);
    s.start(t); s.stop(t + 3.6);
  }

  say(text, opts = {}) {
    if (!this.voice || !window.speechSynthesis) return;
    try {
      if (opts.interrupt) window.speechSynthesis.cancel();
      const u = new SpeechSynthesisUtterance(text);
      u.lang = 'ru-RU';
      const voices = window.speechSynthesis.getVoices();
      const ru = voices.find((v) => v.lang && v.lang.toLowerCase().startsWith('ru'));
      if (ru) u.voice = ru;
      u.rate = opts.rate || 1.05; u.pitch = opts.pitch || 0.8;
      u.volume = Math.min(1, this.volume * 1.1);
      window.speechSynthesis.speak(u);
    } catch (e) { /* ignore */ }
  }
}
