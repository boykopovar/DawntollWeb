import { createShadowTarget } from './spatial/shadow-map.js';
import { lampShadows } from './spatial/lamp-shadows.js';
import { lampCasters } from './spatial/lamp-casters.js';
import { writeHandPose } from './spatial/hand-pose.js';
import { bakeTile } from './materials/procedural-texture.js';
import { cameraPlanes, lightPlanes, partitionAhead, terrainBatches } from './spatial/terrain.js';
import { renderDiagnostics } from './timing/render-diagnostics.js';
import { frameBudget } from './spatial/frame-budget.js';
import { materialDevice } from './materials/device.js';
import { environmentDevice } from './materials/environment.js';
import { linkPrograms } from './programs.js';
import { createGeometry } from './geometry.js';

export async function createPipeline(canvas, screen, preview, sound, vertexSource, fragmentSource, vertices, skyVertex, skyFragment, shadowVertex, shadowFragment, bodyVertices, bodyIndices, distantIndices, tileSource, starsSource) {
  const gl = canvas.getContext('webgl2', { alpha: false, antialias: true, preserveDrawingBuffer: preview });
  if (!gl) throw Error('Для сцены требуется WebGL 2.');
  const [program,skyProgram,depthProgram,tileProgram,starsProgram]=await linkPrograms(gl,[
    [vertexSource,fragmentSource],[skyVertex,skyFragment],[shadowVertex,shadowFragment],
    [skyVertex,tileSource],[skyVertex,starsSource]
  ]);
  const proceduralTile=bakeTile(gl,tileProgram,[skyProgram,program],'proceduralTile',5,1024,1024);
  const starField=bakeTile(gl,starsProgram,[skyProgram],'starField',6,2048,1024);
  const shadows = createShadowTarget(gl, preview || canvas.clientWidth < 600 ? 1024 : 2048);
  const nearShadows = createShadowTarget(gl, 1024);
  const lamps=lampShadows(gl,program,depthProgram,preview);
  const budget = frameBudget(gl, preview);
  const diagnostics = renderDiagnostics(canvas.parentElement);
  gl.useProgram(program);
  const materials = materialDevice(gl, program, depthProgram, preview);
  const environment = environmentDevice(gl, program, skyProgram, preview);
  gl.uniform1i(gl.getUniformLocation(program, 'nearMap'),1);
  const nearWindow = gl.getUniformLocation(program,'nearWindow');
  const shadowWindow = gl.getUniformLocation(depthProgram,'shadowWindow');
  const {buffer, bodyMesh, bodyElements, distantElements, instanceStride, batch, upload, releaseLandscape, releaseLayer, instances} = createGeometry(gl, vertices, bodyVertices, bodyIndices, distantIndices);
  let terrain = batch(true), scenery = batch(false), train = batch(false);
  const actors = batch(false);
  const figures=batch(false,true), self=batch(false,true), distant=batch(false,true,true);
  let foundation=batch(false), groundBatches=terrainBatches(gl), groundIndices=gl.createBuffer();
  let staged=null;

  const localBody = batch(false), heldItem = batch(false), freight = batch(false);
  const candles=batch(false,true), heldCandle=batch(false,true), freightCandles=batch(false,true);
  const camera = gl.getUniformLocation(program, 'camera');
  const rotation = gl.getUniformLocation(program, 'rotation');
  const lens = gl.getUniformLocation(program, 'lens');
  const skyRotation = gl.getUniformLocation(skyProgram, 'rotation');
  const sky = gl.getUniformLocation(skyProgram, 'sky');
  const streamTime = gl.getUniformLocation(program, 'streamTime');
  const surfaceKey = gl.getUniformLocation(program, 'keyDirection');
  const farKey = gl.getUniformLocation(program, 'farKeyDirection');
  function skyUniforms(target) {
    return ['solarDirection','lunarDirection','skyPhase'].map(name=>gl.getUniformLocation(target,name));
  }
  const skyLighting=skyUniforms(skyProgram), surfaceLighting=skyUniforms(program);
  const depthKey = gl.getUniformLocation(depthProgram, 'keyDirection');
  const depthLens = gl.getUniformLocation(depthProgram, 'lens');
  const hand = gl.getUniformLocation(program,'inHand');
  const handTransform=gl.getUniformLocation(program,'handToWorld');
  const shadowHand=gl.getUniformLocation(depthProgram,'inHand');
  const shadowHandTransform=gl.getUniformLocation(depthProgram,'handToWorld');
  const handPose=new Float32Array(16);
  const casters=lampCasters(gl,batch,instances,instanceStride);
  function world(projection, aspect, blend, dawn, departure, includeLocal, planes=null,draw=instances,fpv=false) {
    gl.uniform4f(projection,aspect,blend,dawn,0);
    gl.vertexAttrib3f(7,0,0,0);
    gl.vertexAttrib3f(9,0,0,0);
    if (!includeLocal) { gl.enable(gl.CULL_FACE); gl.frontFace(gl.CCW); }
    draw(actors);
    if (!includeLocal) gl.frontFace(gl.CW);
    draw(candles);
    draw(figures);
    draw(distant);
    if (includeLocal || fpv) { draw(localBody); draw(self); }
    if (includeLocal && !fpv && heldCandle.count) {
      gl.uniform1i(shadowHand,1);
      instances(heldCandle);
      gl.uniform1i(shadowHand,0);
    }
    gl.vertexAttrib3f(9,0,0,0);
    gl.uniform4f(projection,aspect,blend,dawn,departure);
    draw(freightCandles);
    if (!includeLocal) gl.frontFace(gl.CCW);
    draw(train);
    draw(freight);
    gl.uniform4f(projection,aspect,blend,dawn,0);
    draw(scenery,planes);
    if (!includeLocal) gl.disable(gl.CULL_FACE);
    gl.bindVertexArray(terrain.vao);
    gl.vertexAttrib3f(2,0,0,0);
    gl.vertexAttrib3f(3,0,0,0);
    gl.vertexAttrib3f(4,1,1,1);
    gl.vertexAttrib4f(6,0,1,0,0);
    gl.vertexAttrib1f(1,1);
    gl.vertexAttrib2f(8,0,0);
    groundBatches.draw(planes,terrain.count);
    gl.vertexAttrib3f(7,0,0,0);
    draw(foundation);
  }
  gl.enable(gl.DEPTH_TEST);
  let lastFarShadow=-Infinity;
  const farDirection=new Float32Array(3);
  let previousTurn;
  let anchors = [];
  const labels = new Map();
  return {
    async stageLandscape(seed,ground,indices,objects,rollingStock,base) {
      const partition=await partitionAhead(ground,indices);
      const floor=batch(true), walls=batch(false), cars=batch(false), slab=batch(false);
      const batches=terrainBatches(gl), elements=gl.createBuffer();
      gl.bindBuffer(gl.ARRAY_BUFFER,floor.data);
      gl.bufferData(gl.ARRAY_BUFFER,ground.byteLength,gl.STATIC_DRAW);
      const chunk=2*1024*1024;
      for (let offset=0;offset<ground.length;offset+=chunk) {
        gl.bindBuffer(gl.ARRAY_BUFFER,floor.data);
        gl.bufferSubData(gl.ARRAY_BUFFER,offset,ground.subarray(offset,offset+chunk));
        await new Promise(resolve=>setTimeout(resolve,0));
      }
      gl.bindVertexArray(floor.vao);
      gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER,elements);
      gl.bufferData(gl.ELEMENT_ARRAY_BUFFER,batches.prepare(ground,indices,partition),gl.STATIC_DRAW);
      gl.bindVertexArray(null);
      floor.count=partition.elements.length;
      upload(walls,objects,instanceStride,gl.STATIC_DRAW);
      upload(cars,rollingStock,instanceStride,gl.STATIC_DRAW);
      upload(slab,base,instanceStride,gl.STATIC_DRAW);
      if(staged) releaseLandscape(staged.layers,staged.elements);
      staged={seed,layers:[floor,walls,cars,slab],batches,elements};
    },
    activateLandscape(seed) {
      if(staged?.seed!==seed) throw Error('Сцена ещё загружается');
      releaseLandscape([terrain,scenery,train,foundation],groundIndices);
      [terrain,scenery,train,foundation]=staged.layers;
      groundBatches=staged.batches;
      groundIndices=staged.elements;
      staged=null;
      lastFarShadow=-Infinity;
    },
    landscape(ground, indices, objects, rollingStock, base) {
      upload(foundation,base,instanceStride,gl.STATIC_DRAW);
      upload(terrain, ground, 13, gl.STATIC_DRAW);
      gl.bindVertexArray(terrain.vao);
      gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, groundIndices);
      gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, groundBatches.prepare(ground, indices), gl.STATIC_DRAW);
      terrain.count = indices.byteLength / 4;
      gl.bindVertexArray(null);
      upload(scenery, objects, instanceStride, gl.STATIC_DRAW);
      upload(train, rollingStock, instanceStride, gl.STATIC_DRAW);
    },
    upload(bytes, body, cargo) {
      upload(actors, bytes, instanceStride, gl.DYNAMIC_DRAW);
      upload(localBody, body, instanceStride, gl.DYNAMIC_DRAW);
      upload(freight, cargo, instanceStride, gl.DYNAMIC_DRAW);
    },
    markers(points) {
      anchors = points;
      for (let i=0; i<points.length; i+=7) {
        const id=points[i];
        if (!labels.get(id)?.isConnected)
          labels.set(id,screen.querySelector('[data-crewmate="'+id+'"]'));
      }
    },
    poses(others, local, far) {
      if (far != null) upload(distant,far,instanceStride,gl.DYNAMIC_DRAW);
      upload(figures,others,instanceStride,gl.DYNAMIC_DRAW);
      upload(self,local,instanceStride,gl.DYNAMIC_DRAW);
    },
    equip(bytes) { upload(heldItem, bytes, instanceStride, gl.DYNAMIC_DRAW); },
    lamplight(lights,world,hand,rolling) {
      lamps.upload(lights);
      upload(candles,world,instanceStride,gl.DYNAMIC_DRAW);
      upload(heldCandle,hand,instanceStride,gl.DYNAMIC_DRAW);
      upload(freightCandles,rolling,instanceStride,gl.DYNAMIC_DRAW);
    },
    draw(x,y,z,dx,dz,cp,sp,blend,dawn,time,seed,turn,departure,lightX,lightY,lightZ,swing,shadowX,shadowY,radius,
         solarX,solarY,solarZ,moonX,moonY,moonZ,daylight,gold,sunPower,moonPower,fpv,wheelDistance,speed) {
      sound?.listen(x,y,z,dx,dz,cp,sp,departure,wheelDistance,speed);
      function setSky([sun,moon,phase]) {
        gl.uniform3f(sun,solarX,solarY,solarZ);
        gl.uniform3f(moon,moonX,moonY,moonZ);
        gl.uniform4f(phase,daylight,gold,sunPower,moonPower);
      }
      if (screen && turn !== previousTurn) {
        screen.style.setProperty('--map-turn', turn + 'rad');
        previousTurn = turn;
      }
      const now=performance.now();
      const ratio=Math.min(devicePixelRatio,preview ? 1 : 2)*budget.begin(now);
      const width=Math.max(1,Math.round(canvas.clientWidth*ratio)),height=Math.max(1,Math.round(canvas.clientHeight*ratio));
      writeHandPose(handPose,x,y,z,dx,dz,cp,sp,width/height,swing);
      if(canvas.width!==width || canvas.height!==height) {canvas.width=width;canvas.height=height;}
      diagnostics.update(budget.fps,width,height,gl);
      for (let i=0; i<anchors.length; i+=7) {
        const label=labels.get(anchors[i]);
        if (!label) continue;
        const px=anchors[i+1]+anchors[i+4]*blend-x, py=anchors[i+2]+anchors[i+5]*blend-y;
        const pz=anchors[i+3]+anchors[i+6]*blend-z, forward=px*dx+pz*dz;
        const depth=forward*cp+py*sp;
        const nx=(px*dz-pz*dx)*1.6*height/(width*depth);
        const ny=(py*cp-forward*sp)*1.6/depth;
        const visible=depth>.15 && Math.abs(nx)<1 && Math.abs(ny)<1 && (anchors[i]>=0 || Math.hypot(px,py,pz)<18);
        label.style.visibility=visible ? 'visible' : 'hidden';
        if (visible) {
          label.style.left=(50+50*nx)+'%';
          label.style.top=(50-50*ny)+'%';
        }
      }
      gl.useProgram(depthProgram);
      gl.uniformMatrix4fv(shadowHandTransform,false,handPose);
      const foliageChanged=materials.bindDepth();
      gl.uniform3f(depthKey,lightX,lightY,lightZ);
      const directionAgreement=farDirection[0]*lightX+farDirection[1]*lightY+farDirection[2]*lightZ;
      if(foliageChanged || now-lastFarShadow>=100 || directionAgreement<.999) {
        shadows.begin();
        gl.uniform3f(shadowWindow,0,0,160);
        world(depthLens,width/height,blend,dawn,departure,true);
        shadows.end();
        farDirection[0]=lightX; farDirection[1]=lightY; farDirection[2]=lightZ;
        lastFarShadow=now;
      }
      nearShadows.begin();
      gl.uniform3f(shadowWindow,shadowX,shadowY,radius);
      world(depthLens,width/height,blend,dawn,departure,true,lightPlanes(lightX,lightY,lightZ,shadowX,shadowY,radius));
      nearShadows.end();
      const frustum=cameraPlanes(x,y,z,dx,dz,cp,sp,width/height);
      lamps.update(x,y,z,blend,departure,time,handPose,now,foliageChanged,frustum,(planes,face,lx,ly,lz,range)=>{
        if(face===0) {
          for(const layer of [actors,candles,figures,distant,localBody,self,scenery,foundation])
            casters.prepare(layer,lx,ly,lz,range,blend);
          for(const layer of [train,freight,freightCandles]) casters.prepare(layer,lx,ly,lz-departure,range,blend);
        }
        world(depthLens,1,blend,dawn,departure,true,planes,casters.draw);
      });
      shadows.bind(0);
      nearShadows.bind(1);
      gl.viewport(0,0,width,height);
      gl.clear(gl.DEPTH_BUFFER_BIT);
      gl.useProgram(program);
      materials.bind();
      lamps.bind();
      environment.bind(program);
      gl.uniform3f(camera,x,y,z);
      gl.uniform4f(rotation,dx,dz,cp,sp);
      gl.uniform1f(streamTime,time);
      gl.uniform3f(surfaceKey,lightX,lightY,lightZ);
      gl.uniform3fv(farKey,farDirection);
      setSky(surfaceLighting);
      gl.uniform3f(nearWindow,shadowX,shadowY,radius);
      gl.uniformMatrix4fv(handTransform,false,handPose);
      gl.uniform1i(hand,0);
      world(lens,width/height,blend,dawn,departure,false,frustum,instances,fpv);
      gl.depthFunc(gl.LEQUAL);
      gl.depthMask(false);
      gl.bindVertexArray(null);
      gl.useProgram(skyProgram);
      environment.bind(skyProgram);
      setSky(skyLighting);
      gl.uniform4f(skyRotation,dx,dz,cp,sp);
      gl.uniform4f(sky,width/height,dawn,time,seed);
      gl.drawArrays(gl.TRIANGLES,0,3);
      gl.depthMask(true);
      gl.depthFunc(gl.LESS);
      if (!fpv && (heldItem.count || heldCandle.count)) {
        gl.useProgram(program);
        gl.clear(gl.DEPTH_BUFFER_BIT);
        gl.uniform4f(lens,width/height,0,dawn,0);
        gl.uniform1i(hand,1);
        instances(heldItem);
        instances(heldCandle);
      }
      budget.end();
    },
    dispose() {
      if(staged) releaseLandscape(staged.layers,staged.elements);
      for (const layer of [terrain,foundation,scenery,train,actors,localBody,heldItem,freight,figures,self,distant,candles,heldCandle,freightCandles]) {
        releaseLayer(layer);
      }
      gl.deleteBuffer(buffer);
      budget.dispose();
      diagnostics.dispose();
      gl.deleteTexture(proceduralTile);
      gl.deleteTexture(starField);
      gl.deleteBuffer(distantElements);
      gl.deleteBuffer(bodyElements);
      gl.deleteBuffer(bodyMesh);
      gl.deleteBuffer(groundIndices);
      materials.dispose();
      environment.dispose();
      gl.deleteProgram(program);
      gl.deleteProgram(skyProgram);
      gl.deleteProgram(depthProgram);
      shadows.dispose();
      nearShadows.dispose();
      lamps.dispose();
      casters.dispose();
    }
  };
}
