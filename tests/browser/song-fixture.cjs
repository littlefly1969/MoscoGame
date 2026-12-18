const assert = require('node:assert/strict');

const title = 'Girasoli notturni';
const artist = 'Rita Nuvola';
const button = (page, name) => page.getByRole('button', { name, exact: true });

// Original low-volume 440 Hz tone, mono PCM16, entirely in memory.
function wav() {
  const hz = 8000, samples = hz * 35;
  const bytes = Buffer.alloc(44 + samples * 2);
  bytes.write('RIFF');
  bytes.writeUInt32LE(bytes.length - 8, 4);
  bytes.write('WAVEfmt ', 8);
  bytes.writeUInt32LE(16, 16);
  bytes.writeUInt16LE(1, 20);
  bytes.writeUInt16LE(1, 22);
  bytes.writeUInt32LE(hz, 24);
  bytes.writeUInt32LE(hz * 2, 28);
  bytes.writeUInt16LE(2, 32);
  bytes.writeUInt16LE(16, 34);
  bytes.write('data', 36);
  bytes.writeUInt32LE(samples * 2, 40);
  for (let i = 0; i < samples; i++)
    bytes.writeInt16LE(Math.round(600 * Math.sin(2 * Math.PI * 440 * i / hz)), 44 + i * 2);
  return { name: title + ' - ' + artist + '.wav', mimeType: 'audio/wav', buffer: bytes };
}

async function registerPlayer(host,audio) {
  const origin = new URL(host.url()).origin;
  await host.getByText('Le mie risorse', { exact: true }).click();
  await host.getByRole('navigation', {name:'Risorse della regia'}).getByRole('button',{name:'Lettori audio',exact:true}).click();
  await host.getByLabel('Nome del lettore').fill('Salotto');
  await button(host, 'Registra lettore').click();
  const token = await host.getByLabel('Codice del lettore').inputValue();

  await audio.goto(origin + '/audio');
  await audio.getByLabel('Codice del lettore').fill(token);
  await audio.getByLabel('Brani locali').setInputFiles(wav());
  const [catalog] = await Promise.all([
    audio.waitForRequest('**/api/player/catalog'), button(audio, 'Attiva lettore').click(),
  ]);
  assert.deepEqual(catalog.postDataJSON(), { tracks: [{ title, artist, durationMs: 35000 }] });
  await audio.getByText('Pronto a suonare', { exact: true }).waitFor();
  return token;
}

module.exports = {title,wav,registerPlayer};
