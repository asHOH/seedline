// Independent rejection sampler. Pick a top-left cell uniformly on the full
// rectangular lattice, rejecting clipped corners, overlaps and illegal positions.
const seen = Array.from({length:3},()=>new Int32Array(121));
const empty = new Int8Array(121);
for(let i=0;i<121;i++){
  const dx = Math.abs(i%11-5),dy=Math.abs(Math.floor(i/11)-5);
  empty[i] = +(dx+dy>7);
}
const board = new Int8Array(121);
let seed=125009;
function rng(n){
  seed ^= seed<<13; seed ^= seed>>>17; seed ^= seed<<5;
  return Math.floor((seed>>>0)*n/4294967296);
}
function place(w,h,rarity){
  again:for(let a=0;a<5000;a++){
    const x=rng(12-w),y=rng(12-h),i=x+y*11;
    for(let row=0;row<h;row++) for(let col=0;col<w;col++) if(board[i+row*11+col]) continue again;
    for(let row=0;row<h;row++) for(let col=0;col<w;col++) {
      const p=i+row*11+col;
      board[p]=1;
      if(rarity>=0) seen[rarity][p]++;
    }
    return;
  }
  throw 'placement failed';
}
const n=3000000;
for(let k=0;k<n;k++){
  board.set(empty);
  place(4,4,-1); place(1,3,-1); place(1,3,-1); place(2,2,-1);
  place(2,2,0);place(2,2,1);place(2,2,2);
}
const input = require('node:path').join(__dirname, '..', 'crystal-sphere-cells.csv');
const data = require('node:fs').readFileSync(input, 'utf8').trim().split(/\r?\n/).slice(1);
if (data.length !== 97) throw new Error('Expected 97 covered cells');
let maxZ=0, mse=0, maxErr=0;
for(const row of data){
  const [col,y,...raw]=row.split(',');
  const i=col.charCodeAt(0)-65+(+y-1)*11;
  for(let k=0;k<3;k++){
    const p=+raw[k]/100;
    const err=seen[k][i]/n-p;
    const z=Math.abs(err)/Math.sqrt(p*(1-p)/n);
    maxZ=Math.max(z,maxZ);mse+=z*z;maxErr=Math.max(maxErr,Math.abs(err));
  }
}
console.log(n+' random boards, '+3*data.length+' coverage probabilities. max |z| '+maxZ+', rms z '+Math.sqrt(mse/(3*data.length))+', max abs error '+(100*maxErr)+' percentage points.');
if (!(maxZ <= 5)) throw new Error('Deviation exceeds five standard errors');
