import fs from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { Resvg } from '../data/vendor/soaring-symbols/renderer/node_modules/@resvg/resvg-js/index.js';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const packageRoot = process.argv[2] ?? path.join(root, 'data/vendor/soaring-symbols/package');
const source = path.join(packageRoot, 'dist/airlines');
const output = path.join(root, 'src/TakeAFlight.App/Assets/Airlines');

const version = '0.6.2';
const metadata = JSON.parse(await fs.readFile(path.join(packageRoot, 'package.json'), 'utf8'));
if (metadata.version !== version) throw new Error(`Expected soaring-symbols ${version}, got ${metadata.version}`);
const airlines = JSON.parse(await fs.readFile(path.join(packageRoot, 'dist/airlines.json'), 'utf8'));
const sharedCodes = {
  AI: 'air-india', AS: 'alaska-airlines', AV: 'avianca', EY: 'etihad-airways',
  LH: 'lufthansa', QR: 'qatar-airways', SL: 'thai-lion-air',
  TK: 'turkish-airlines', WN: 'southwest-airlines'
};
const airlineSlugs = new Map();
for (const airline of airlines) {
  const { iata, slug, marks, assets, defunct } = airline;
  if (!/^[A-Z0-9]{2}$/.test(iata) || defunct || !(assets?.icon?.color || assets?.logo?.color)) continue;
  if (sharedCodes[iata] && sharedCodes[iata] !== slug) continue;
  if (airlineSlugs.has(iata)) throw new Error(`Ambiguous IATA code ${iata}`);
  airlineSlugs.set(iata, marks ?? slug);
}
airlineSlugs.set('ITA', 'ita-airways');

await fs.mkdir(output, { recursive: true });
const manifest = [`# Soaring Symbols ${version} | code|light|dark`];
for (const [code, slug] of [...airlineSlugs].sort(([a], [b]) => a.localeCompare(b))) {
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
  const darkVariant = sourceSvg === lightSvg ? darkSvg : darkLogoSvg;
  const darkSource = await fs.access(darkVariant).then(() => darkVariant, () => null);
  if (darkSource) {
    const dark = await fs.readFile(darkSource, 'utf8');
    darkName = `${code}-dark.png`;
    await fs.writeFile(path.join(output, darkName), new Resvg(dark, { fitTo: { mode: 'width', value: 96 } }).render().asPng());
  }
  manifest.push(`${code}|${lightName}|${darkName}`);
}

await fs.writeFile(path.join(output, 'available-logos.txt'), `${manifest.join('\n')}\n`);
for (const file of ['LICENSE', 'DISCLAIMER.md']) {
  await fs.copyFile(path.join(packageRoot, file), path.join(output, `SoaringSymbols-${file}`));
}
console.log(`Generated ${airlineSlugs.size} Soaring Symbols entries.`);
