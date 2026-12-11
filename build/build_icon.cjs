const fs = require('fs');
const path = require('path');
const crypto = require('crypto');

const IMG = 'C:\\Users\\Public\\keyworld-tools\\apfs.img';
const img = fs.readFileSync(IMG);
const sha256 = (b) => crypto.createHash('sha256').update(b).digest('hex');

const plist = img.toString('utf8', 675840, 701119);
const f2 = plist.split('<key>files2</key>')[1].split('<key>rules</key>')[0];
const byHash = new Map();
let m;
const re = /<key>([^<]+)<\/key>\s*<dict>\s*<key>hash2<\/key>\s*<data>([\s\S]*?)<\/data>/g;
while ((m = re.exec(f2))) byHash.set(Buffer.from(m[2].replace(/\s/g, ''), 'base64').toString('hex'), m[1]);

// find the icns: starts with 'icns' magic
let p = 0, icnsStart = -1, icnsLen = 0;
while ((p = img.indexOf(Buffer.from('icns'), p)) !== -1) {
  const size = img.readUInt32BE(p + 4);
  if (size > 1000 && p + size <= img.length) {
    const h = sha256(img.subarray(p, p + size));
    if (byHash.has(h)) { icnsStart = p; icnsLen = size; break; }
  }
  p += 4;
}
if (icnsStart < 0) { console.log('icns not found'); process.exit(1); }
const icns = img.subarray(icnsStart, icnsStart + icnsLen);
fs.writeFileSync(path.join(__dirname, '_Keyworld.icns'), icns);
console.log('icns found', icnsLen);

// list chunks, collect PNG payloads
const chunks = [];
let o = 8;
while (o + 8 <= icns.length) {
  const type = icns.toString('latin1', o, o + 4);
  const size = icns.readUInt32BE(o + 4);
  if (size < 8 || o + size > icns.length) break;
  chunks.push({ type, size, data: icns.subarray(o + 8, o + size) });
  o += size;
}
console.log(chunks.map(c => c.type + ':' + c.size).join(' '));

// build ICO from PNG chunks (PNG-in-ICO is supported on Vista+)
function pngSize(buf) {
  const w = buf.readUInt32BE(16), h = buf.readUInt32BE(20);
  return { w, h };
}
const pngChunks = chunks.filter(c => c.data.slice(0, 8).equals(Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a])));
const picked = [];
const seen = new Set();
for (const c of pngChunks) { if (pngSize(c.data).w > 256) continue;
  const { w, h } = pngSize(c.data);
  if (seen.has(w)) continue;
  seen.add(w);
  picked.push({ w, h, data: c.data });
}
picked.sort((a, b) => a.w - b.w);
console.log('png sizes', picked.map(p => p.w));

const header = Buffer.alloc(6);
header.writeUInt16LE(0, 0);
header.writeUInt16LE(1, 2);
header.writeUInt16LE(picked.length, 4);
const entries = [];
const blobs = [];
let offset = 6 + 16 * picked.length;
for (const p of picked) {
  const e = Buffer.alloc(16);
  e.writeUInt8(p.w >= 256 ? 0 : p.w, 0);
  e.writeUInt8(p.h >= 256 ? 0 : p.h, 1);
  e.writeUInt8(0, 2);
  e.writeUInt8(0, 3);
  e.writeUInt16LE(1, 4);
  e.writeUInt16LE(32, 6);
  e.writeUInt32LE(p.data.length, 8);
  e.writeUInt32LE(offset, 12);
  offset += p.data.length;
  entries.push(e);
  blobs.push(p.data);
}
const ico = Buffer.concat([header].concat(entries).concat(blobs));
fs.writeFileSync(path.join(__dirname, 'app.ico'), ico);
console.log('ico bytes', ico.length);
