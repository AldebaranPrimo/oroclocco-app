// Genera le icone dell'app dal disegno vettoriale docs/logo/oroclocco-app.svg:
// - PNG da 192 e 512 pixel: servono a Chrome quando si installa la pagina come applicazione, perché con la sola icona
//   SVG piccola la giudica insufficiente e disegna un'icona con l'iniziale;
// - PNG «maskable» da 512 pixel, quella che Android ritaglia a cerchio o a goccia;
// - favicon.ico (16, 32 e 48 pixel), per i programmi che chiedono /favicon.ico senza leggere la pagina.
// Finiscono in web/public, che Vite copia così com'è nel sito compilato. Si rilancia solo quando cambia il disegno:
// `node scripts/genera-icone-app.mjs` in web.
import { chromium } from '@playwright/test'
import { readFile, writeFile } from 'node:fs/promises'
import { fileURLToPath } from 'node:url'

const ICO_SIZES = [16, 32, 48]

const svg = await readFile(new URL('../../docs/logo/oroclocco-app.svg', import.meta.url), 'utf8')

/** Scrive un file in web/public. */
async function save(name, content) {
  const out = fileURLToPath(new URL(`../public/${name}`, import.meta.url))
  await writeFile(out, content)
  console.log(`scritta ${out}`)
}

/** Unisce le PNG in un file .ico: intestazione, una voce di 16 byte per immagine, poi le immagini così come sono. */
function toIco(images) {
  const header = Buffer.alloc(6 + 16 * images.length)
  header.writeUInt16LE(1, 2) // tipo: icona
  header.writeUInt16LE(images.length, 4)
  let offset = header.length
  images.forEach(({ size, png }, index) => {
    const entry = 6 + 16 * index
    header.writeUInt8(size, entry) // larghezza
    header.writeUInt8(size, entry + 1) // altezza
    header.writeUInt16LE(1, entry + 4) // piani di colore
    header.writeUInt16LE(32, entry + 6) // bit per pixel
    header.writeUInt32LE(png.length, entry + 8)
    header.writeUInt32LE(offset, entry + 12)
    offset += png.length
  })
  return Buffer.concat([header, ...images.map(({ png }) => png)])
}

const browser = await chromium.launch()
try {
  const page = await browser.newPage()

  /** Disegna l'SVG alla misura chiesta, trasparente solo fuori dagli angoli. */
  async function render(size, { maskable = false } = {}) {
    await page.setViewportSize({ width: size, height: size })
    await page.setContent(
      `<style>html,body{margin:0;background:transparent}svg{display:block;width:${size}px;height:${size}px}</style>${svg}`,
    )
    if (maskable) {
      // Fondo senza angoli arrotondati e disegno ridotto dentro il cerchio centrale largo l'80% (raggio 204,8), la sola
      // parte che il ritaglio garantisce. Il punto (256, 270) del disegno va al centro: da lì i piedi, la parte più
      // lontana, distano 268, che ridotti al 76% fanno 204.
      await page.evaluate(() => {
        document.querySelector('#fondo').removeAttribute('rx')
        document.querySelector('#disegno').setAttribute('transform', 'translate(256 256) scale(.76) translate(-256 -270)')
      })
    }
    return page.locator('svg').screenshot({ omitBackground: true })
  }

  for (const size of [192, 512]) await save(`icone/oroclocco-${size}.png`, await render(size))
  await save('icone/oroclocco-maskable-512.png', await render(512, { maskable: true }))

  const images = []
  for (const size of ICO_SIZES) images.push({ size, png: await render(size) })
  await save('favicon.ico', toIco(images))
} finally {
  await browser.close()
}
