import { riverBuffer, soundBuffer } from './synthesis.js';

const actionRadius=16;
const ambienceRadius=8;

function position(node,x,y,z) {
  if(node.positionX) {
    node.positionX.value=x;
    node.positionY.value=y;
    node.positionZ.value=-z;
  } else node.setPosition(x,y,-z);
}

function mixer(ctx) {
  const master=ctx.createGain(), limiter=ctx.createDynamicsCompressor();
  master.gain.value=.58;
  limiter.threshold.value=-12;
  limiter.ratio.value=5;
  master.connect(limiter).connect(ctx.destination);
  const sounds=new Map(), voices=new Set();
  const ear=ctx.listener;
  let eyeX=0,eyeY=0,eyeZ=0,lastTick=-1,lastStroke=0;
  const panner=radius=>{
    const pan=ctx.createPanner();
    pan.panningModel='equalpower';
    pan.distanceModel='linear';
    pan.refDistance=1;
    pan.maxDistance=radius;
    pan.rolloffFactor=1;
    return pan;
  };
  const exhaustPan=panner(70);
  exhaustPan.rolloffFactor=.55;
  exhaustPan.connect(master);
  const river=ctx.createBufferSource(), riverGain=ctx.createGain(), riverPan=panner(ambienceRadius);
  const riverFilter=ctx.createBiquadFilter();
  riverFilter.type='lowpass';
  riverFilter.frequency.value=9000;
  riverGain.gain.value=0;
  riverPan.rolloffFactor=0;
  river.buffer=riverBuffer(ctx);
  river.loop=true;
  river.connect(riverGain).connect(riverPan).connect(riverFilter).connect(master);
  river.start();

  const motorPan=panner(32);
  motorPan.connect(master);
  let motor=null;
  function rotors(x,y,z,flying,pilot,travel,climb) {
    const time=ctx.currentTime;
    if (!flying) {
      if (!motor) return;
      const {gain, voices}=motor;
      gain.gain.setTargetAtTime(0,time,.065);
      for (const voice of voices) {
        voice.frequency.setTargetAtTime(40,time,.09);
        voice.stop(time+.35);
      }
      motor=null;
      return;
    }
    position(motorPan,pilot ? eyeX : x,pilot ? eyeY : y,pilot ? eyeZ : z);
    if (!motor) {
      const gain=ctx.createGain();
      const filter=ctx.createBiquadFilter();
      filter.type='lowpass';
      filter.frequency.value=400;
      filter.Q.value=.55;
      gain.gain.value=0;
      filter.connect(gain).connect(motorPan);
      const voices=['triangle','sawtooth'].map((shape,i)=>{
        const voice=ctx.createOscillator();
        voice.type=shape;
        voice.frequency.value=35+i*2;
        voice.connect(filter);
        voice.onended=()=>{
          voice.disconnect();
          if (i===1) { filter.disconnect(); gain.disconnect(); }
        };
        voice.start();
        return voice;
      });
      motor={gain,filter,voices};
    }
    const rise=Math.max(0,climb), sink=Math.max(0,-climb);
    const pitch=108+42*rise+21*travel-17*sink;
    const spread=6+9*travel+4*sink;
    motor.voices[0].frequency.setTargetAtTime(pitch,time,.13);
    motor.voices[1].frequency.setTargetAtTime(pitch+spread,time,.13);
    motor.filter.frequency.setTargetAtTime(475+810*rise+490*travel+120*sink,time,.15);
    const gain=.095*(1+.28*rise+.16*travel-.12*sink);
    motor.gain.gain.setTargetAtTime(pilot ? gain*.5 : gain,time,.11);
  }

  function play(kind,x,y,z,level,seed,radius=actionRadius) {
    const horn=kind==='signalHorn';
    const distance=Math.hypot(x-eyeX,y-eyeY,z-eyeZ);
    if(!horn && (voices.size>=36 || distance>=radius)) return;
    const variant=horn ? 0 : (seed>>>0)%4, key=kind+variant;
    if(!sounds.has(key)) sounds.set(key,soundBuffer(ctx,kind,variant));
    const source=ctx.createBufferSource(), gain=ctx.createGain(), pan=panner(radius);
    source.buffer=sounds.get(key);
    source.playbackRate.value=horn ? 1 : .95+((seed>>>3)%101)*.001;
    if(horn) pan.rolloffFactor=0;
    gain.gain.value=horn ? Math.max(0,Math.min(level,.9))*(1-.28*Math.min(1,distance/160)) : level;
    position(pan,x,y,z);
    source.connect(gain).connect(pan).connect(master);
    voices.add(source);
    source.onended=()=>{
      voices.delete(source);
      source.disconnect(); gain.disconnect(); pan.disconnect();
    };
    source.start();
  }
  return {
    listen(x,y,z,dx,dz,cp,sp,departure,distance,speed) {
      eyeX=x; eyeY=y; eyeZ=z;
      position(ear,x,y,z);
      position(exhaustPan,0,2.7,departure+4.9);
      if (distance===0) lastStroke=0;
      if (speed>.001) {
        const spacing=Math.PI*.57/2;
        lastStroke=Math.max(lastStroke,Math.floor(distance/spacing)-1);
        const horizon=distance+speed*.65;
        while ((lastStroke+1)*spacing<=horizon) {
          const stroke=++lastStroke, key='exhaust'+(stroke%4);
          if(!sounds.has(key)) sounds.set(key,soundBuffer(ctx,'exhaust',stroke%4));
          const pulse=ctx.createBufferSource();
          pulse.buffer=sounds.get(key);
          pulse.connect(exhaustPan);
          pulse.onended=()=>pulse.disconnect();
          pulse.start(ctx.currentTime+Math.max(0,(stroke*spacing-distance)/speed));
        }
      }
      if(ear.forwardX) {
        ear.forwardX.value=dx*cp; ear.forwardY.value=sp; ear.forwardZ.value=-dz*cp;
        ear.upX.value=-dx*sp; ear.upY.value=cp; ear.upZ.value=dz*sp;
      } else ear.setOrientation(dx*cp,sp,-dz*cp,-dx*sp,cp,dz*sp);
    },
    ambience(x,z,inside,departed,tick,seed,droneX,droneY,droneZ,flying,pilot,travel,climb) {
      rotors(droneX,droneY,droneZ,flying && !departed,pilot,travel,climb);
      const time=ctx.currentTime;
      const distance=Math.hypot(x-eyeX,.18-eyeY,z-eyeZ);
      const near=departed ? 0 : Math.max(0,1-distance/ambienceRadius);
      position(riverPan,x,.18,z);
      riverFilter.frequency.setTargetAtTime(inside ? 1350 : 9000,time,.23);
      riverGain.gain.setTargetAtTime(.47*near*near*(3-2*near)*(inside ? .42 : 1),time,.16);
      if(tick!==lastTick && lastTick>=0) {
        if(!departed && (tick+(seed>>>0)%109)%109===0) play('metalHit',0,1,-5,.34,tick,ambienceRadius);
        if(!departed && tick>880 && (tick+(seed>>>0)%71)%71===0) {
          const angle=seed%31+Math.floor(tick/71)*2.4;
          play('bird',eyeX+Math.cos(angle)*5,eyeY+3,eyeZ+Math.sin(angle)*5,inside ? .14 : .28,tick,ambienceRadius);
        }
      }
      lastTick=tick;
    },
    playSounds(names,points,tick) {
      names.forEach((name,i)=>{
        const k=i*4;
        play(name,points[k],points[k+1],points[k+2],points[k+3],tick*71+i*13+Math.round(points[k]*17),name==='signalHorn' ? 350 : name==='scrapClatter' ? 24 : actionRadius);
      });
    }
  };
}

export function valleyAudio(screen) {
  const toggle=screen.closest('.game').querySelector('[data-game-sound]');
  const events=new AbortController();
  const options={signal:events.signal};
  let ctx, bus, disposed=false;
  try { toggle.checked=localStorage.getItem('dawntoll.sound')!=='off'; } catch {}
  const Audio=window.AudioContext??window.webkitAudioContext;
  toggle.disabled=!Audio;
  function enable() {
    if(toggle.disabled || disposed || !toggle.checked || document.hidden) return;
    if(!ctx) {
      try { ctx=new Audio(); bus=mixer(ctx); }
      catch {
        ctx?.close().catch(()=>{});
        ctx=null;
        toggle.disabled=true;
        toggle.checked=false;
        return;
      }
    }
    if(ctx.state!=='running') ctx.resume().catch(()=>{});
  }
  function sync() {
    if(document.hidden || !toggle.checked) { if(ctx) ctx.suspend().catch(()=>{}); }
    else enable();
  }
  toggle.addEventListener('change',()=>{
    try { localStorage.setItem('dawntoll.sound',toggle.checked?'on':'off'); } catch {}
    sync();
  },options);
  for(const name of ['pointerup','keydown']) screen.addEventListener(name,enable,options);
  document.addEventListener('visibilitychange',sync,options);
  if(navigator.userActivation?.hasBeenActive) enable();
  function active() { return ctx?.state==='running' && toggle.checked && !document.hidden; }
  return {
    listen(...pose) { if(active()) bus.listen(...pose); },
    ambience(...state) { if(active()) bus.ambience(...state); },
    playSounds(...batch) { if(active()) bus.playSounds(...batch); },
    dispose() {
      disposed=true;
      events.abort();
      if(ctx) ctx.close().catch(()=>{});
    }
  };
}
