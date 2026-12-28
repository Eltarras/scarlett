// Four invented games, drawn on a canvas. Each keeps its own state, so a suspended one really does come back where it was.
// Logical height is 360; the width follows the screen. step(state, dt, w) moves it, tap(state) is the A button.
const GAMES=(()=>{
  const H=360,TAU=Math.PI*2;
  const rnd=n=>{const x=Math.sin(n*127.1+11.7)*43758.5453;return x-Math.floor(x)};
  const mod=(a,b)=>((a%b)+b)%b;
  function grad(c,x0,y0,x1,y1,...stops){const g=c.createLinearGradient(x0,y0,x1,y1);stops.forEach((s,i)=>g.addColorStop(i/(stops.length-1),s));return g}
  function glow(c,x,y,r,color){const g=c.createRadialGradient(x,y,0,x,y,r);g.addColorStop(0,color);g.addColorStop(1,'transparent');c.fillStyle=g;c.fillRect(x-r,y-r,r*2,r*2)}
  function ridge(c,w,x,base,amp,len,seed,fill){
    c.fillStyle=fill;c.beginPath();c.moveTo(0,H);
    for(let i=0;i<=w+16;i+=16){const p=(i+x)/len;c.lineTo(i,base-amp*(.5+.28*Math.sin(p*TAU+seed)+.16*Math.sin(p*TAU*2.3+seed*3)+.08*Math.sin(p*TAU*5.1+seed*7)))}
    c.lineTo(w+16,H);c.closePath();c.fill();
  }
  const trail=new Image();trail.decoding='async';trail.src='assets/trailbound.jpg';

  const relay={id:'relay',name:'Rooftop Relay',what:'A courier crossing the city by night. Press A to jump.',hud:s=>s.got+' letters',glow:'#ff7f9f',
    fresh:()=>({x:0,y:0,v:0,got:0,taken:{},t:0}),
    left:()=>({x:2630,y:0,v:0,got:17,taken:{},t:9}),
    roof(i){const g=i<2?0:rnd(i*3.3);return{x:i*250,w:250-34-g*44,y:236+Math.round(rnd(i*7.7)*5)*9}},
    tap(s){if(s.on){s.v=-330;s.on=false}},
    step(s,dt){
      s.t+=dt;const px=s.x+150;s.x+=150*dt;
      const i=Math.floor((px+4)/250),r=this.roof(i),over=px+4<r.x+r.w,ground=r.y;
      if(!s.abs)s.abs=ground-1;
      s.v+=760*dt;s.abs+=s.v*dt;s.on=false;
      if(over&&s.abs>=ground&&s.abs<ground+30&&s.v>=0){s.abs=ground;s.v=0;s.on=true}
      else if(s.abs>H+30){const n=this.roof(i+1);s.x=n.x-150+12;s.abs=n.y-90;s.v=0} // back on the next roof
      const k=Math.round(px/125);
      if(!s.taken[k]&&Math.abs(px-k*125)<12&&Math.abs(s.abs-22-this.letterY(k))<30){s.taken[k]=1;s.got++}
      if(s.on&&over&&r.x+r.w-px<0)s.on=false;
    },
    letterY(k){const r=this.roof(Math.floor(k*125/250));return r.y-(k%2?26:78)},
    draw(c,w,s,still){
      c.fillStyle=grad(c,0,0,0,H,'#141233','#43265c','#b2506b','#f2a27e');c.fillRect(0,0,w,H);
      glow(c,w*.72,120,130,'#ffe3c033');c.fillStyle='#ffeed6';c.beginPath();c.arc(w*.72,120,34,0,TAU);c.fill();
      for(let i=0;i<40;i++){c.fillStyle='#ffffff'+(rnd(i)>.5?'70':'38');c.fillRect(rnd(i+3)*w,rnd(i+9)*130,1.6,1.6)}
      const layer=(sp,sz,base,fill,win,sd)=>{const o=s.x*sp,n0=Math.floor(o/sz);for(let n=n0;n<n0+w/sz+2;n++){const h=40+rnd(n+sd)*90,x=n*sz-o,b=sz-4;c.fillStyle=fill;c.fillRect(x,base-h,b,H);
        if(rnd(n+sd+2)>.6)c.fillRect(x+b*.45,base-h-22,3,22);
        c.fillStyle=win;for(let a=0;a<4;a++)for(let e=0;e<8;e++)if(rnd(n*31+a*7+e*3+sd)>.62)c.fillRect(x+7+a*(b-14)/4,base-h+10+e*15,5,7)}};
      layer(.12,62,250,'#5b2f5f','#ffc98f55',1);layer(.3,88,290,'#371f4b','#ffd79f88',5);
      const i0=Math.floor(s.x/250)-1;
      for(let i=i0;i<i0+w/250+3;i++){const r=this.roof(i),x=r.x-s.x;c.fillStyle='#160f26';c.fillRect(x,r.y,r.w,H);c.fillStyle='#ffa98a';c.fillRect(x,r.y,r.w,3);
        c.fillStyle='#160f26';c.fillRect(x+28,r.y-20,26,20);c.fillRect(x+24,r.y-24,34,5);
        c.fillStyle='#ffd79f';for(let a=0;a<4;a++)for(let e=0;e<4;e++)if(rnd(i*17+a*5+e)>.55)c.fillRect(x+22+a*44,r.y+24+e*26,14,12)}
      const k0=Math.floor(s.x/125);
      for(let k=k0;k<k0+w/125+2;k++)if(!s.taken[k]){const x=k*125-s.x,y=this.letterY(k)+Math.sin(s.t*3+k)*3;glow(c,x,y,20,'#fff3d060');c.fillStyle='#fff6e2';c.fillRect(x-9,y-6,18,12);c.strokeStyle='#d8637f';c.lineWidth=1.4;c.beginPath();c.moveTo(x-9,y-6);c.lineTo(x,y+1);c.lineTo(x+9,y-6);c.stroke()}
      const y=s.abs||this.roof(Math.floor((s.x+150)/250)).y,x=150,run=s.on||still?Math.sin(s.x*.09):.7;
      c.lineCap='round';c.strokeStyle='#0b0716';c.lineWidth=5;
      c.beginPath();c.moveTo(x,y-18);c.lineTo(x+run*10,y-1);c.moveTo(x,y-18);c.lineTo(x-run*10,y-1);c.stroke();
      c.lineWidth=9;c.beginPath();c.moveTo(x,y-20);c.lineTo(x+3,y-33);c.stroke();
      c.fillStyle='#0b0716';c.beginPath();c.arc(x+6,y-43,6.5,0,TAU);c.fill();c.fillStyle='#e8a13c';c.fillRect(x-11,y-34,9,12);
      c.strokeStyle='#ff6f91';c.lineWidth=4;c.beginPath();c.moveTo(x+3,y-37);c.quadraticCurveTo(x-12,y-42+Math.sin(s.t*9)*3,x-26,y-36+Math.sin(s.t*9+1)*5);c.stroke();
    }};

  const buoys={id:'buoys',name:'Nine Buoys',what:'A small boat and nine dark buoys. Press A beside one to light it.',hud:s=>s.lit+' of 9 lit',glow:'#5fd0c5',
    fresh:()=>({x:0,t:0,lit:0,on:{},flash:0}),left:()=>({x:700,t:8,lit:2,on:{1:1,2:1},flash:0}),
    wave:(x,t)=>250+Math.sin(x*.018+t*1.3)*9+Math.sin(x*.041-t*.9)*5,
    tap(s){s.flash=1;const n=Math.round((s.x+190)/300);if(n>0&&!s.on[n]&&Math.abs(n*300-s.x-190)<62){s.on[n]=1;s.lit++;if(s.lit>9)s.lit=1}},
    step(s,dt){s.t+=dt;s.x+=72*dt;s.flash=Math.max(0,s.flash-dt*2.2)},
    draw(c,w,s){
      c.fillStyle=grad(c,0,0,0,270,'#0b1f3a','#1f5570','#e79a78','#ffd9a0');c.fillRect(0,0,w,H);
      glow(c,w*.62,232,190,'#fff0c890');c.fillStyle='#fff1cf';c.beginPath();c.arc(w*.62,226,30,0,TAU);c.fill();
      c.fillStyle='#ffffff2e';for(let i=0;i<6;i++){const x=mod(rnd(i)*w*1.3-s.x*.05*(1+rnd(i+4)),w*1.3)-60,y=50+rnd(i+8)*90;c.beginPath();c.ellipse(x,y,50+rnd(i)*40,6,0,0,TAU);c.ellipse(x+24,y-7,28,7,0,0,TAU);c.fill()}
      ridge(c,w,s.x*.08,236,44,520,2,'#33536a');ridge(c,w,s.x*.16+90,244,26,360,5,'#23405a');
      const lx=mod(w*.86-s.x*.16,w*1.6)-40;c.fillStyle='#1a3148';c.fillRect(lx-7,170,14,70);c.fillRect(lx-10,163,20,8);const a=s.t*.8;c.save();c.globalAlpha=.28;c.fillStyle='#fff3c4';c.beginPath();c.moveTo(lx,162);c.lineTo(lx+Math.cos(a)*300,162+Math.sin(a)*26-22);c.lineTo(lx+Math.cos(a)*300,162+Math.sin(a)*26+22);c.fill();c.restore();c.fillStyle='#fff3c4';c.fillRect(lx-5,156,10,8);
      const sea=(dy,f,ph)=>{c.fillStyle=f;c.beginPath();c.moveTo(0,H);for(let x=0;x<=w+12;x+=12)c.lineTo(x,this.wave(x+s.x,s.t+ph)+dy);c.lineTo(w+12,H);c.fill()};
      sea(-14,'#2c6a7d',3);
      const n0=Math.max(1,Math.floor(s.x/300));
      for(let n=n0;n<n0+w/300+2;n++){const x=n*300-s.x,y=this.wave(n*300,s.t)-4,on=s.on[n];if(on)glow(c,x,y-34,60,'#ffd98ab0');c.save();c.translate(x,y);c.rotate(Math.sin(s.t*1.4+n)*.12);c.fillStyle='#d9583f';c.beginPath();c.moveTo(-13,6);c.lineTo(13,6);c.lineTo(5,-24);c.lineTo(-5,-24);c.fill();c.fillStyle='#fff';c.fillRect(-9,-9,18,6);c.fillStyle=on?'#fff0b8':'#22303c';c.beginPath();c.arc(0,-31,6.5,0,TAU);c.fill();c.restore()}
      const by=this.wave(s.x+190,s.t);c.save();c.translate(190,by-2);c.rotate(Math.cos((s.x+190)*.018+s.t*1.3)*.12);
      if(s.flash)glow(c,22,-24,70*s.flash+20,'#fff1b8c0');
      c.fillStyle='#fff7ea';c.beginPath();c.moveTo(0,-74);c.quadraticCurveTo(34,-42,26,-14);c.lineTo(0,-14);c.fill();c.fillStyle='#f3aebc';c.beginPath();c.moveTo(-3,-66);c.quadraticCurveTo(-26,-40,-22,-14);c.lineTo(-3,-14);c.fill();
      c.fillStyle='#4a2a22';c.fillRect(-3,-76,3,70);c.fillStyle='#7c3f2d';c.beginPath();c.moveTo(-36,-8);c.lineTo(40,-8);c.quadraticCurveTo(30,14,8,14);c.lineTo(-16,14);c.quadraticCurveTo(-32,12,-36,-8);c.fill();c.fillStyle='#f5d7a8';c.fillRect(-35,-8,74,3);c.restore();
      sea(12,'#174a61',0);sea(40,'#0f354b',1.4);sea(70,'#0a2436',2.6);
    }};

  const parcel={id:'parcel',name:'Parcel Orbit',what:'Deliver parcels between small planets. Press A to fire the engine.',hud:s=>s.got+' parcels',glow:'#9b8cff',
    fresh:()=>({x:0,y:170,v:0,t:0,got:0,taken:{},fire:0}),left:()=>({x:900,y:150,v:-20,t:5,got:5,taken:{},fire:0}),
    tap(s){s.v=-165;s.fire=1},
    at:k=>95+rnd(k*5.1)*150,
    step(s,dt){s.t+=dt;s.x+=120*dt;s.v+=300*dt;s.y+=s.v*dt;s.fire=Math.max(0,s.fire-dt*3);if(s.y<40){s.y=40;s.v=20}if(s.y>300){s.y=300;s.v=-150;s.fire=.6}
      const k=Math.round((s.x+170)/210);if(k>0&&!s.taken[k]&&Math.abs(k*210-s.x-170)<26&&Math.abs(this.at(k)-s.y)<34){s.taken[k]=1;s.got++}},
    draw(c,w,s){
      c.fillStyle=grad(c,0,0,w*.6,H,'#0c0a24','#241a52','#5a2f73');c.fillRect(0,0,w,H);
      glow(c,w*.25,90,220,'#7a5cff30');glow(c,w*.85,270,240,'#ff7ba62a');
      for(let i=0;i<90;i++){const d=.02+rnd(i)*.1;c.fillStyle=rnd(i+1)>.8?'#ffe8c4':'#ffffffb0';const r=.7+rnd(i+2)*1.3;c.fillRect(mod(rnd(i+5)*w-s.x*d,w),rnd(i+7)*H,r,r)}
      const planet=(x,y,r,a,b,ring)=>{if(ring){c.strokeStyle=ring;c.lineWidth=r*.16;c.beginPath();c.ellipse(x,y,r*1.75,r*.42,-.3,Math.PI,TAU);c.stroke()}
        c.save();c.beginPath();c.arc(x,y,r,0,TAU);c.clip();c.fillStyle=a;c.fillRect(x-r,y-r,r*2,r*2);c.fillStyle='#ffffff22';c.fillRect(x-r,y-r*.45,r*2,r*.2);c.fillRect(x-r,y+r*.2,r*2,r*.12);c.fillStyle=b;c.beginPath();c.arc(x+r*.5,y+r*.34,r*1.05,0,TAU);c.globalAlpha=.55;c.fill();c.restore();
        if(ring){c.strokeStyle=ring;c.lineWidth=r*.16;c.beginPath();c.ellipse(x,y,r*1.75,r*.42,-.3,0,Math.PI);c.stroke()}};
      planet(mod(w*.78-s.x*.1,w*1.5)-60,120,58,'#f2a766','#8a3f52','#ffdfb8');planet(mod(w*.3-s.x*.22,w*1.7)-60,262,34,'#69c6c0','#1f4f7a');
      const g=mod(-s.x*.45,w*2)-w*.2;planet(g,H+70,130,'#6a5bd8','#241a52');
      const k0=Math.max(1,Math.floor(s.x/210));
      for(let k=k0;k<k0+w/210+2;k++)if(!s.taken[k]){const x=k*210-s.x,y=this.at(k)+Math.sin(s.t*2+k)*5;glow(c,x,y,30,'#ffdca050');c.save();c.translate(x,y);c.rotate(Math.sin(s.t+k)*.3);c.fillStyle='#d99a5b';c.fillRect(-12,-10,24,20);c.fillStyle='#b87843';c.fillRect(-12,4,24,6);c.fillStyle='#fff0d6';c.fillRect(-3,-10,6,20);c.restore()}
      c.save();c.translate(170,s.y);c.rotate(Math.max(-.5,Math.min(.5,s.v/420)));
      const f=12+s.fire*26+Math.sin(s.t*40)*3;c.fillStyle='#ffb35c';c.beginPath();c.moveTo(-24,-7);c.lineTo(-24-f,0);c.lineTo(-24,7);c.fill();c.fillStyle='#fff2c2';c.beginPath();c.moveTo(-24,-4);c.lineTo(-24-f*.5,0);c.lineTo(-24,4);c.fill();
      c.fillStyle='#d8456b';c.beginPath();c.moveTo(-12,-10);c.lineTo(-30,-22);c.lineTo(-24,0);c.lineTo(-30,22);c.lineTo(-12,10);c.fill();
      c.fillStyle='#f6f1ff';c.beginPath();c.moveTo(-26,-9);c.quadraticCurveTo(8,-20,34,0);c.quadraticCurveTo(8,20,-26,9);c.fill();c.fillStyle='#c9c0e6';c.beginPath();c.moveTo(-26,9);c.quadraticCurveTo(8,20,34,0);c.quadraticCurveTo(6,8,-26,2);c.fill();
      c.fillStyle='#2f2a6b';c.beginPath();c.arc(9,-2,6,0,TAU);c.fill();c.fillStyle='#8fe3ff';c.beginPath();c.arc(8,-3,3.6,0,TAU);c.fill();c.restore();
    }};

  const bound={id:'trailbound',name:'Trailbound',what:'A long walk to a cabin by the lake. Press A to walk on.',hud:s=>Math.round(s.left)+' m to the cabin',glow:'#f3aebc',
    fresh:()=>({t:0,left:420,go:0,p:0}),left:()=>({t:0,left:300,go:0,p:.3}),
    tap(s){s.go=1.1},
    step(s,dt){s.t+=dt;if(s.go>0){s.go-=dt;s.p+=dt*.045;s.left-=dt*14;if(s.left<0)s.left=420}},
    draw(c,w,s){
      c.fillStyle='#1d2b2a';c.fillRect(0,0,w,H);
      if(trail.naturalWidth){const z=1.1+.09*Math.sin(s.p*2),r=Math.max(w/trail.naturalWidth,H/trail.naturalHeight)*z,iw=trail.naturalWidth*r,ih=trail.naturalHeight*r,bob=s.go>0?Math.sin(s.t*9)*1.6:0;c.drawImage(trail,(w-iw)*(.72+.26*Math.sin(s.p)),(H-ih)*.62+bob,iw,ih)}
      for(let i=0;i<22;i++){const x=mod(rnd(i)*w+Math.sin(s.t*.5+i)*26-s.p*300,w),y=170+rnd(i+4)*170+Math.sin(s.t*.8+i*2)*14;c.globalAlpha=.35+.45*Math.sin(s.t*2+i);if(c.globalAlpha>0)glow(c,x,y,7,'#ffe9a0');c.globalAlpha=1}
    }};
  return{H,list:[relay,buoys,bound,parcel],ready:new Promise(r=>{if(trail.complete)r();else trail.onload=trail.onerror=()=>r()})};
})();
