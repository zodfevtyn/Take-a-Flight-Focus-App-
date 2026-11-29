import fs from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { Resvg } from '../data/vendor/soaring-symbols/renderer/node_modules/@resvg/resvg-js/index.js';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const source = path.join(root, 'data/vendor/soaring-symbols/package/dist/airlines');
const output = path.join(root, 'src/TakeAFlight.App/Assets/Airlines');

const airlineSlugs = {
  AA: 'american-airlines',
  AC: 'air-canada',
  AF: 'air-france',
  AI: 'air-india',
  AR: 'aerolineas-argentinas',
  AS: 'alaska-airlines',
  AV: 'avianca',
  AY: 'finnair',
  B6: 'jetblue-airways',
  BA: 'british-airways',
  BR: 'eva-air',
  CA: 'air-china',
  CX: 'cathay-pacific',
  CZ: 'china-southern-airlines',
  DL: 'delta-air-lines',
  DY: 'norwegian-air-shuttle',
  EI: 'aer-lingus',
  EK: 'emirates',
  ET: 'ethiopian-airlines',
  IB: 'iberia',
  ITA: 'ita-airways',
  JL: 'japan-airlines',
  KE: 'korean-air',
  KL: 'klm',
  KQ: 'kenya-airways',
  LA: 'latam-airlines-chile',
  LH: 'lufthansa',
  LO: 'lot-polish-airlines',
  LX: 'swiss-international-air-lines',
  MU: 'china-eastern-airlines',
  NH: 'all-nippon-airways',
  NZ: 'air-new-zealand',
  OS: 'austrian-airlines',
  QF: 'qantas',
  QR: 'qatar-airways',
  SK: 'scandinavian-airlines',
  SQ: 'singapore-airlines',
  TG: 'thai-airways-international',
  TK: 'turkish-airlines',
  TP: 'tap-air-portugal',
  UA: 'united-airlines',
  VN: 'vietnam-airlines',
  VS: 'virgin-atlantic'
};

await fs.mkdir(output, { recursive: true });
const manifest = ['# Soaring Symbols 0.6.1 | code|light|dark'];
for (const [code, slug] of Object.entries(airlineSlugs)) {
  const directory = path.join(source, slug);
  const lightSvg = path.join(directory, 'icon.svg');
  const logoSvg = path.join(directory, 'logo.svg');
  const darkSvg = path.join(directory, 'icon-dark.svg');
  const darkLogoSvg = path.join(directory, 'logo-dark.svg');
  const sourceSvg = await fs.access(lightSvg).then(() => lightSvg, () => logoSvg);
  const svg = await fs.readFile(sourceSvg, 'utf8');
  const renderer = new Resvg(svg, { fitTo: { mode: 'width', value: 96 } });
  const lightName = `${code}.png`;
  await fs.writeFile(path.join(output, lightName), renderer.render().asPng());

  let darkName = lightName;
  const darkSource = await fs.access(darkSvg).then(() => darkSvg, () => fs.access(darkLogoSvg).then(() => darkLogoSvg, () => null));
  if (darkSource) {
    const dark = await fs.readFile(darkSource, 'utf8');
    darkName = `${code}-dark.png`;
    await fs.writeFile(path.join(output, darkName), new Resvg(dark, { fitTo: { mode: 'width', value: 96 } }).render().asPng());
  }
  manifest.push(`${code}|${lightName}|${darkName}`);
}

await fs.writeFile(path.join(output, 'available-logos.txt'), `${manifest.join('\n')}\n`);
for (const file of ['LICENSE', 'DISCLAIMER.md']) {
  await fs.copyFile(path.join(root, 'data/vendor/soaring-symbols/package', file), path.join(output, `SoaringSymbols-${file}`));
}
console.log(`Generated ${Object.keys(airlineSlugs).length} local airline logos.`);
