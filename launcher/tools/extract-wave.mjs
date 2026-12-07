// Copies the GLSL template literals out of glass-wave-renderer.ts (Distortion Waves, MIT, Jakub Antalik), with its
// two interpolations filled in from glass-wave-model.ts (LUMPS, COVER_ZONE). Otherwise unchanged.
// node extract-wave.mjs <glass-wave-renderer.ts> <glass-wave-model.ts> <outDir>
import fs from 'fs';
const src = fs.readFileSync(process.argv[2], 'utf8');
const model = fs.readFileSync(process.argv[3], 'utf8');
const num = (n) => Number(model.match(new RegExp('export const ' + n + ' = ([0-9.]+)'))[1]);
const LUMPS = num('LUMPS'), COVER_ZONE = num('COVER_ZONE');
for (const name of ['VERT', 'BLUR_FRAG', 'COPY_FRAG', 'MAIN_FRAG', 'DOT_VERT', 'DOT_FRAG']) {
  const head = 'const ' + name + ' = `';
  const start = src.indexOf(head);
  if (start < 0) throw new Error(name + ' not found');
  let body = src.slice(start + head.length, src.indexOf('`', start + head.length));
  body = body.replaceAll('${LUMPS}', String(LUMPS)).replaceAll('${COVER_ZONE.toFixed(1)}', COVER_ZONE.toFixed(1));
  if (body.includes('${')) throw new Error(name + ': unhandled interpolation ' + body.match(/\$\{[^}]*\}/)[0]);
  const out = process.argv[4] + '/' + name.toLowerCase() + (name.endsWith('VERT') ? '.vert' : '.frag');
  fs.writeFileSync(out, body);
  console.log(out, body.split('\n').length, 'lines');
}
