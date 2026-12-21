// Prove del menu laterale in un browser vero: sullo schermo largo, aperto, stringe il calendario senza coprirlo e chiuso
// gli lascia tutta la larghezza, ricordando la scelta; dal menu si passa da una pagina all'altra, con quella mostrata
// evidenziata e le impostazioni della sola pagina che ne ha; sul telefono si apre sopra la pagina e si chiude dopo la
// scelta o toccando lo sfondo. A menu chiuso la barra mostra la O del logo, che apre il menu, dallo stesso punto da cui
// parte la O del logo intero; con la riduzione del movimento non c'è animazione. In nessun caso la pagina scorre di lato.
import { expect, test, type Page } from '@playwright/test'

// Settimana propria di queste prove, senza voci: il database è condiviso per tutta l'esecuzione.
const DAY = '2026-08-03'

/** Apre il calendario sulla settimana delle prove e aspetta la griglia; raccoglie gli errori della pagina. */
async function open(page: Page): Promise<string[]> {
  const errors: string[] = []
  page.on('pageerror', (error) => errors.push(error.message))
  page.on('console', (message) => { if (message.type() === 'error') errors.push(message.text()) })
  await page.goto(`/?date=${DAY}`)
  await page.locator('[data-date]').first().waitFor()
  return errors
}

/** Pulsante della barra che apre e chiude il menu; esatto, perché una voce con «menu» nella descrizione non lo confonda. */
const menuButton = (page: Page) => page.getByRole('button', { name: 'Menu', exact: true })

/** Vero se la pagina è più larga della finestra e quindi scorre di lato. */
const scrollsSideways = (page: Page) =>
  page.evaluate(() => document.documentElement.scrollWidth > document.documentElement.clientWidth)

/** Larghezza utile della finestra, senza la barra di scorrimento. */
const clientWidth = (page: Page) => page.evaluate(() => document.documentElement.clientWidth)

/** Bordo destro dell'ultima colonna dei giorni: segue la larghezza che FullCalendar ha dato alla griglia. */
async function lastDayRight(page: Page): Promise<number> {
  const box = (await page.locator('[data-date]').last().boundingBox())!
  return box.x + box.width
}

test('a 1280 px il menu aperto stringe il calendario senza coprirlo, chiuso gli lascia tutta la larghezza', async ({ page }) => {
  const errors = await open(page)
  const menu = page.locator('[data-app-menu]')
  const calendar = page.locator('main.calendar')
  const width = await clientWidth(page)

  // Aperto di norma: la colonna sta a sinistra, il calendario comincia dove finisce.
  await expect(menu).toBeVisible()
  await expect(menuButton(page)).toHaveAttribute('aria-expanded', 'true')
  const menuBox = (await menu.boundingBox())!
  const openBox = (await calendar.boundingBox())!
  expect(menuBox.x).toBe(0)
  expect(menuBox.height).toBeGreaterThanOrEqual(899)
  expect(openBox.x).toBeGreaterThanOrEqual(menuBox.x + menuBox.width)
  expect(openBox.x + openBox.width).toBeLessThanOrEqual(width + 0.5)
  expect(await lastDayRight(page)).toBeLessThanOrEqual(width)
  expect(await scrollsSideways(page)).toBe(false)

  // Chiuso: il calendario va a tutta larghezza e la griglia si allarga con lui.
  await menuButton(page).click()
  await expect(menu).toBeHidden()
  // La colonna si chiude con un'animazione: si aspetta che arrivi in fondo.
  await expect.poll(async () => (await calendar.boundingBox())!.x).toBe(0)
  const closedBox = (await calendar.boundingBox())!
  expect(closedBox.width).toBeGreaterThan(openBox.width + 200)
  expect(Math.abs(closedBox.width - width)).toBeLessThan(1)
  await expect.poll(() => lastDayRight(page)).toBeGreaterThan(width - 40)
  expect(await scrollsSideways(page)).toBe(false)

  // La scelta resta alla pagina successiva.
  await page.reload()
  await page.locator('[data-date]').first().waitFor()
  await expect(menu).toBeHidden()
  await menuButton(page).click()
  await expect(menu).toBeVisible()
  await expect.poll(async () => (await calendar.boundingBox())!.x).toBeGreaterThanOrEqual(menuBox.width)
  expect(errors).toEqual([])
})

test('a menu chiuso la barra mostra la O del logo, che apre il menu; aperto, il logo intero e le tre righe per chiuderlo', async ({ page }) => {
  const errors = await open(page)
  const column = page.locator('[data-app-menu]')
  const brand = page.getByRole('img', { name: 'oroclocco' })
  const buttonO = page.locator('[data-menu-o]')
  const bars = page.locator('[data-menu-bars]')

  // Aperto: il logo intero largo quanto la colonna meno 16 px per lato, le tre righe nella barra, la O della barra nascosta.
  await expect(brand).toBeVisible()
  const columnBox = (await column.boundingBox())!
  const brandSvg = (await page.locator('.app-brand-letters').boundingBox())!
  expect(brandSvg.x).toBe(16)
  expect(brandSvg.width).toBe(columnBox.width - 32)
  await expect(buttonO).toBeHidden()
  await expect(bars).toHaveCSS('opacity', '1')

  // Le tre righe chiudono il menu; resta la O, nello stesso punto da cui parte la O del logo.
  await menuButton(page).click()
  await expect(menuButton(page)).toHaveAttribute('aria-expanded', 'false')
  await expect(buttonO).toBeVisible()
  await expect(brand).toBeHidden()
  await expect(bars).toHaveCSS('opacity', '0')
  const [fromButton, fromBrand] = await page.evaluate(() =>
    ['[data-menu-o]', '[data-brand-o]'].map((selector) => document.querySelector(selector)!.getBoundingClientRect().toJSON()))
  expect(fromButton).toEqual(fromBrand)
  // La O sta sul pulsante: il clic sul suo cerchio riapre il menu.
  const circle = (await buttonO.locator('circle').boundingBox())!
  await page.mouse.click(circle.x + circle.width / 2, circle.y + circle.height / 2)
  await expect(menuButton(page)).toHaveAttribute('aria-expanded', 'true')
  await expect(brand).toBeVisible()
  await expect(buttonO).toBeHidden()
  // A fine apertura la O del logo è al suo posto, cioè dove la mette il logo intero.
  await expect.poll(() => page.locator('[data-brand-o]').evaluate((element) => getComputedStyle(element).transform)).toBe('none')
  expect(await scrollsSideways(page)).toBe(false)
  expect(errors).toEqual([])
})

test('con la riduzione del movimento il menu si apre e si chiude senza animazione', async ({ page }) => {
  await page.emulateMedia({ reducedMotion: 'reduce' })
  const errors = await open(page)
  // Transizioni del menu in corso; quelle del pulsante di OpenVue al passaggio del mouse non contano.
  const menuAnimations = () => page.evaluate(() => document.getAnimations()
    .filter((animation) => !(animation.effect as KeyframeEffect | null)?.target?.classList.contains('p-button')).length)
  await menuButton(page).click()
  // Subito, senza aspettare: niente transizioni in corso e colonna già chiusa.
  expect(await menuAnimations()).toBe(0)
  expect(await page.locator('[data-app-menu]').evaluate((element) => element.getBoundingClientRect().width)).toBe(0)
  await expect(page.locator('[data-menu-o]')).toBeVisible()
  await menuButton(page).click()
  expect(await menuAnimations()).toBe(0)
  expect(await page.locator('[data-app-menu]').evaluate((element) => element.getBoundingClientRect().width)).toBe(232)
  expect(errors).toEqual([])
})

test('dal menu si passa da una pagina all\'altra, con quella mostrata evidenziata e le sole sue impostazioni', async ({ page }) => {
  const errors = await open(page)
  const current = page.locator('[data-app-menu] [aria-current="page"]')
  await expect(current).toHaveText('Calendario')
  await expect(page.getByRole('menuitem', { name: 'Solo giorni lavorativi' })).toBeVisible()

  for (const label of ['Progetti', 'Diario', 'Esportazione', 'Ore fatturate', 'Anagrafica progetti', 'Clienti', 'Impostazioni']) {
    await page.getByRole('menuitem', { name: label, exact: true }).click()
    await expect(page.getByRole('heading', { name: label, exact: true })).toBeVisible()
    await expect(current).toHaveText(label)
    // Le impostazioni del calendario restano al calendario; gli avvisi ci sono su ogni pagina.
    await expect(page.getByRole('menuitem', { name: 'Solo giorni lavorativi' })).toHaveCount(0)
    await expect(page.getByRole('menuitem', { name: /avvisi/i })).toBeVisible()
    expect(await scrollsSideways(page)).toBe(false)
  }

  await page.getByRole('menuitem', { name: 'Calendario', exact: true }).click()
  await page.locator('[data-date]').first().waitFor()
  await expect(current).toHaveText('Calendario')
  await expect(page.getByRole('menuitem', { name: 'Solo giorni lavorativi' })).toBeVisible()
  expect(errors).toEqual([])
})

test('a 400 px il menu si apre sopra la pagina e si chiude dopo la scelta o toccando lo sfondo', async ({ page }) => {
  await page.setViewportSize({ width: 400, height: 800 })
  const errors = await open(page)
  const menu = page.locator('[data-app-menu]')
  const content = page.locator('.app-page')
  const backdrop = page.locator('[data-menu-backdrop]')

  // Chiuso di norma, e la pagina non scorre di lato.
  await expect(menu).toBeHidden()
  expect(await scrollsSideways(page)).toBe(false)
  const before = (await content.boundingBox())!

  // Aperto, copre la pagina invece di stringerla.
  await menuButton(page).click()
  await expect(menu).toBeVisible()
  await expect(backdrop).toBeVisible()
  const menuBox = (await menu.boundingBox())!
  expect(menuBox.x).toBe(0)
  expect(menuBox.height).toBeGreaterThanOrEqual(799)
  expect(await content.boundingBox()).toEqual(before)
  expect(await scrollsSideways(page)).toBe(false)

  // La scelta di una pagina lo chiude.
  await page.getByRole('menuitem', { name: 'Anagrafica progetti', exact: true }).click()
  await expect(page.getByRole('heading', { name: 'Anagrafica progetti', exact: true })).toBeVisible()
  await expect(menu).toBeHidden()
  await expect(backdrop).toHaveCount(0)
  expect(await scrollsSideways(page)).toBe(false)

  // Un tocco sullo sfondo, a destra del menu, lo chiude senza cambiare pagina.
  await menuButton(page).click()
  await expect(menu).toBeVisible()
  await page.mouse.click(390, 400)
  await expect(menu).toBeHidden()
  await expect(page.getByRole('heading', { name: 'Anagrafica progetti', exact: true })).toBeVisible()
  expect(errors).toEqual([])
})
