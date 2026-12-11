function randomStream(seed) {
  let state=seed>>>0;
  return ()=>((state=(Math.imul(state,1664525)+1013904223)>>>0)/4294967296);
}

const rate=24000;
const tau=Math.PI*2;

export function soundBuffer(context,kind,variant) {
  const random=randomStream(kind.split('').reduce((n,c)=>Math.imul(n,31)+c.charCodeAt(0),variant+1));
  const samples=new Float32Array(rate*(kind==='signalHorn' ? 5 : 3));
  let used=0;
  function layer(start,seconds,generate) {
    const offset=Math.round(start*rate), count=Math.min(samples.length-offset,Math.ceil(seconds*rate));
    for(let i=0;i<count;i++) {
      const t=i/rate;
      const edge=Math.min(1,i/32,(count-1-i)/90);
      samples[offset+i]+=edge*generate(t,t/seconds);
    }
    used=Math.max(used,offset+count);
  }
  function ring(at,hz,seconds,gain,bend=0) {
    const f=hz*(.97+.06*random());
    layer(at,seconds,(t,u)=>gain*Math.exp(-5*u)*Math.sin(tau*f*t*(1+bend*u*.5)));
  }
  function rustle(at,seconds,cutoff,gain,attack=.03) {
    let low=0,base=0;
    const follow=1-Math.exp(-tau*cutoff/rate);
    layer(at,seconds,(t,u)=>{
      low+=follow*(2*random()-1-low);
      base+=.016*(low-base);
      return (low-base)*gain*Math.min(1,u/attack)*Math.exp(-3.8*u);
    });
  }
  function crunch(seconds,grains,brightness) {
    ring(0,83,.13,.32,-.4);
    for(let i=0;i<grains;i++) rustle(random()*seconds,.014+.045*random(),brightness*(.45+random()),.18+.26*random());
  }
  function metal(at,pitch,strength) {
    rustle(at,.045,2900,strength*.52);
    for(const [ratio,duration,level] of [[1,.55,.48],[2.43,.30,.23],[3.92,.17,.13],[6.17,.09,.08]])
      ring(at,pitch*ratio,duration,strength*level);
  }
  function wood(at,strength) {
    rustle(at,.12,1450,.65*strength);
    ring(at,138,.18,.60*strength,-.12);
    ring(at,342,.11,.26*strength);
  }
  function bubbles(at,count,spread) {
    for(let i=0;i<count;i++) ring(at+random()*spread,390+random()*980,.025+.055*random(),.05+.12*random(),.65);
  }
  switch(kind) {
    case 'grass': crunch(.09,8,1050); rustle(.034,.17,2300,.26,.23); break;
    case 'gravel': crunch(.12,16,4600); break;
    case 'board': wood(0,.84); rustle(.075,.12,670,.23,.22); break;
    case 'steel': ring(0,82,.12,.43); metal(.008,357,.55); break;
    case 'exhaust':
      rustle(0,.29,1700,.75,.07);
      rustle(.045,.17,530,.47,.12);
      ring(0,82,.16,.34,-.39);
      break;
    case 'steamValve':
      rustle(0,1.35,3900,.68,.09);
      rustle(.22,.96,1350,.38,.16);
      break;
    case 'signalHorn':
      for (const [at,seconds] of [[0,.48],[.72,3.8]]) {
        for (const hz of [302,381,449])
          layer(at,seconds,(t,u)=>.24*Math.min(1,t*18)*Math.min(1,(1-u)*9)*
            Math.sin(tau*hz*t+.65*Math.sin(13*t)));
        rustle(at,seconds,940,.24,.14);
      }
      break;
    case 'splash': rustle(0,.32,2500,.84); bubbles(.018,17,.21); break;
    case 'wash': rustle(0,.55,2100,.62,.23); bubbles(.06,30,.4); break;
    case 'swing': rustle(0,.19,2800,.65,.49); break;
    case 'batSwing': rustle(0,.27,1300,.9,.45); rustle(.09,.12,3700,.24,.25); break;
    case 'walkerWindup':
    case 'wireWindup':
      ring(0,89,.25,.50,-.22);
      ring(.025,176,.23,.26,-.18);
      rustle(0,.28,1100,.70,.19);
      if(kind==='wireWindup') {
        for(const at of [.035,.104,.172,.238]) {
          rustle(at,.042,4300,.29);
          ring(at,950+random()*260,.086,.36,-.08);
          ring(at,2080+random()*520,.052,.23);
        }
      }
      break;
    case 'scuff': rustle(0,.24,1250,.46,.31); break;
    case 'toss': rustle(0,.17,1450,.52,.33); break;
    case 'metalHit': metal(0,284,.91); break;
    case 'scrapClatter': metal(0,610,1); metal(.075,420,.82); metal(.19,780,.42); break;
    case 'repair': metal(0,346,.74); metal(.17,304,.92); break;
    case 'clink': metal(0,730,.52); break;
    case 'take': rustle(0,.10,1700,.45); ring(.035,483,.085,.19); break;
    case 'woodHit': wood(0,1.15); break;
    case 'hammerWood': wood(0,1.20); ring(0,640,.09,.38); break;
    case 'hammerMetal': metal(0,465,1.05); ring(0,132,.13,.43); break;
    case 'boardsCrack': wood(0,.72); rustle(.03,.20,3100,.74); rustle(.10,.09,5200,.42); break;
    case 'boardsBreak':
      wood(0,1.14); crunch(.25,21,3300); rustle(.15,.31,1800,.76); break;
    case 'armorRattle':
      metal(0,223,.78); metal(.092,346,.54); rustle(.12,.17,2100,.34); break;
    case 'ladder':
      wood(0,.63); ring(.04,280,.17,.33,-.23); break;
    case 'roofShot':
      ring(0,60,.55,1.48,-.38); ring(0,114,.25,.96,-.24); rustle(0,.48,2500,1.5);
      rustle(.16,.71,890,.64); metal(.04,190,.43); break;
    case 'roofImpact':
      ring(0,70,.36,1.12,-.33); crunch(.27,24,1760); rustle(.03,.55,750,.74); break;
    case 'impact': ring(0,112,.19,.83,-.65); rustle(.006,.12,2150,.94); break;
    case 'fall': wood(.016,.65); ring(0,69,.31,.8,-.4); rustle(.06,.32,820,.60); break;
    case 'breath': case 'growl': case 'hurt': {
      const seconds=kind==='hurt' ? .34 : kind==='breath' ? .8 : .66;
      const pitch=kind==='hurt'?128:66+random()*14;
      let throat=0;
      layer(0,seconds,(t,u)=>{
        const phase=tau*pitch*t*(1-.18*u)+.5*Math.sin(t*37);
        throat+=.095*(random()*2-1-throat);
        const voice=.48*Math.sin(phase)+.26*Math.sin(phase*3)+.12*Math.sin(phase*7);
        return Math.sin(Math.PI*u)**1.4*(throat*.96+voice*(kind==='breath' ? .09 : .52))*(.8+.2*Math.sin(29*t));
      });
      break;
    }
    case 'bird':
      for(const at of [0,.16,.38]) layer(at,.11,(t,u)=>.28*Math.sin(Math.PI*u)**2*Math.sin(tau*t*(2050+530*u)));
      break;
    case 'whistle':
      for(const hz of [302,381,449]) layer(0,1.85,(t,u)=>.22*Math.min(1,t*5)*Math.min(1,(1-u)*7)*Math.sin(tau*hz*t+.8*Math.sin(13*t)));
      rustle(0,1.6,940,.26,.24); break;
    default: throw new Error('Unknown sound: '+kind);
  }
  const buffer=context.createBuffer(1,used,rate);
  const channel=buffer.getChannelData(0);
  for(let i=0;i<used;i++) channel[i]=Math.tanh(samples[i]);
  return buffer;
}

export function riverBuffer(context) {
  const random=randomStream(17281);
  const length=rate*4, overlap=rate>>2;
  const samples=new Float32Array(length+overlap);
  let low=0,mid=0,phase=0,frequency=0,bubble=0;
  for(let i=0;i<samples.length;i++) {
    const n=random()*2-1;
    low+=.022*(n-low);
    mid+=.27*(n-mid);
    if(random()<.0018) { bubble=.13+.22*random(); frequency=380+1150*random(); phase=0; }
    phase+=tau*frequency/rate; frequency*=1.00013; bubble*=.997;
    samples[i]=.68*mid+.32*low+bubble*Math.sin(phase);
  }
  const buffer=context.createBuffer(1,length,rate);
  const data=buffer.getChannelData(0);
  data.set(samples.subarray(0,length));
  for(let i=0;i<overlap;i++) {
    const blend=i/overlap;
    data[i]=samples[length+i]*(1-blend)+samples[i]*blend;
  }
  return buffer;
}
