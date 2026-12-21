// Prove delle lingue e del Paese delle festività in un browser vero: il passaggio all'inglese dalla pagina «Impostazioni»
// ridisegna menu e titolo del calendario senza ricaricare e resta dopo una ricarica; i numeri si scrivono nel formato
// della lingua e un numero ambiguo si rifiuta senza salvare nulla; il Paese «nessuno» toglie le festività dal calendario e
// «IT» le rimette; un cambio fatto da fuori (API o MCP) arriva alla pagina aperta con l'avviso dal vivo; il manifest
// dell'app è nella lingua scelta.
// Il database è condiviso per tutta l'esecuzione e le altre prove si aspettano l'italiano con le festività italiane: dopo
// ogni prova lingua e Paese tornano «it» e «IT», anche se la prova fallisce.
import { expect, test, type APIRequestContext, type Page } from '@playwright/test'

declare global {
  interface Window { languageReady?: boolean; languageDocument?: boolean }
}

interface Client { name: string; hourlyRateCents: number | null }

/** Salva lingua e/o Paese da fuori, come farebbe un'altra scheda; country 'none' toglie il Paese. */
async function saveSettings(request: APIRequestContext, data: { language?: string; country?: string }): Promise<void> {
  const response = await request.patch('/api/settings', { data })
  expect(response.ok(), `/api/settings: ${await response.text()}`).toBeTruthy()
}

/** Chiama uno strumento MCP, come Claude Code, e ne restituisce il risultato. */
async function mcp(request: APIRequestContext, name: string, args: Record<string, unknown>) {
  const response = await request.post('/mcp', {
    headers: { Accept: 'application/json, text/event-stream', 'Content-Type': 'application/json' },
    data: { jsonrpc: '2.0', id: 1, method: 'tools/call', params: { name, arguments: args } },
  })
  expect(response.ok()).toBeTruthy()
  const text = await response.text()
  const payload = JSON.parse(text.split('\n').find((line) => line.startsWith('data: '))?.slice(6) ?? text)
  expect(payload.result?.isError, text).toBeFalsy()
  return JSON.parse(payload.result.content[0].text)
}

/**
 * Apre il calendario sulla data indicata e aspetta che il canale dal vivo sia iscritto (primo «ping»): da lì nessun avviso
 * sfugge. Lascia su window un segno che una ricarica cancellerebbe. Restituisce gli errori della pagina.
 */
async function openCalendar(page: Page, day: string): Promise<string[]> {
  const errors: string[] = []
  page.on('pageerror', (error) => errors.push(error.message))
  page.on('console', (message) => { if (message.type() === 'error') errors.push(message.text()) })
  await page.addInitScript(() => {
    const Original = window.EventSource
    window.EventSource = class extends Original {
      constructor(url: string | URL, init?: EventSourceInit) {
        super(url, init)
        this.addEventListener('ping', () => { window.languageReady = true })
      }
    }
  })
  await page.goto(`/?date=${day}`)
  await page.locator('[data-date]').first().waitFor()
  await page.waitForFunction(() => window.languageReady === true)
  await page.evaluate(() => { window.languageDocument = true })
  return errors
}

/** Vero se la pagina è ancora quella aperta da openCalendar, cioè non è stata ricaricata. */
const sameDocument = (page: Page) => page.evaluate(() => window.languageDocument === true)

/** Sceglie un valore in una tendina della pagina «Impostazioni» e aspetta che il servizio lo abbia salvato. */
async function chooseSetting(page: Page, select: string, value: string): Promise<void> {
  const saved = page.waitForResponse((response) => response.url().endsWith('/api/settings') && response.request().method() === 'PATCH')
  await page.locator(select).selectOption(value)
  expect((await saved).ok()).toBeTruthy()
}

/** Compila la finestra del cliente nuovo con sigla e tariffa e preme il pulsante di aggiunta (label nella lingua attiva). */
async function submitClient(page: Page, newClient: string, add: string, name: string, rate: string): Promise<void> {
  await page.getByRole('button', { name: newClient, exact: true }).click()
  const dialog = page.getByRole('dialog')
  await dialog.locator('#client-name').fill(name)
  await dialog.locator('#client-rate').fill(rate)
  await dialog.getByRole('button', { name: add, exact: true }).click()
}

const readClient = async (request: APIRequestContext, name: string): Promise<Client | undefined> =>
  ((await (await request.get('/api/clients')).json()) as Client[]).find((client) => client.name === name)

// Lunedì 30 marzo 2026: con i soli giorni lavorativi la settimana finisce venerdì 3 aprile, senza festività.
const WEEK = '2026-03-30'

test.afterEach(async ({ request }) => {
  await saveSettings(request, { language: 'it', country: 'IT' })
})

test('dalla pagina «Impostazioni» l\'inglese ridisegna menu e calendario senza ricaricare, e resta dopo una ricarica', async ({ page }) => {
  const errors = await openCalendar(page, WEEK)
  await expect(page.locator('.toolbar-title')).toHaveText('30 marzo – 3 aprile 2026')
  await expect(page.locator('html')).toHaveAttribute('lang', 'it')

  await page.getByRole('menuitem', { name: 'Impostazioni', exact: true }).click()
  await chooseSetting(page, '#settings-language', 'en')
  await expect(page.getByRole('heading', { name: 'Settings', exact: true })).toBeVisible()
  await expect(page.getByRole('menuitem', { name: 'Calendar', exact: true })).toBeVisible()
  await expect(page.getByRole('menuitem', { name: 'Calendario', exact: true })).toHaveCount(0)
  await expect(page.locator('html')).toHaveAttribute('lang', 'en')

  await page.getByRole('menuitem', { name: 'Calendar', exact: true }).click()
  await expect(page.locator('.toolbar-title')).toHaveText('30 March – 3 April 2026')
  expect(await sameDocument(page)).toBe(true)

  await page.reload()
  await expect(page.locator('.toolbar-title')).toHaveText('30 March – 3 April 2026')
  await expect(page.getByRole('menuitem', { name: 'Settings', exact: true })).toBeVisible()
  expect(errors).toEqual([])
})

test('i numeri seguono la lingua: 1,250.50 in inglese e 1.250,50 in italiano; 1,200 e 1.200 sono ambigui e non si salvano', async ({ page, request }) => {
  await saveSettings(request, { language: 'en' })
  const errors = await openCalendar(page, WEEK)
  await page.getByRole('menuitem', { name: 'Clients', exact: true }).click()

  await submitClient(page, 'New client', 'Add', 'LINGUE_EN', '1,250.50')
  await expect(page.getByRole('dialog')).toHaveCount(0)
  expect((await readClient(request, 'LINGUE_EN'))?.hourlyRateCents).toBe(125050)

  await submitClient(page, 'New client', 'Add', 'LINGUE_EN_DUBBIO', '1,200')
  await expect(page.getByText('Invalid or ambiguous number: write for example 1250.50 or 1,250.50.')).toBeVisible()
  await expect(page.getByRole('dialog')).toBeVisible()
  expect(await readClient(request, 'LINGUE_EN_DUBBIO')).toBeUndefined()
  await page.getByRole('dialog').getByRole('button', { name: 'Cancel', exact: true }).click()

  // Il cambio di lingua arriva dal vivo anche qui: la stessa tariffa si mostra nel formato italiano.
  await saveSettings(request, { language: 'it' })
  await expect(page.getByRole('heading', { name: 'Clienti', exact: true })).toBeVisible()

  await submitClient(page, 'Nuovo cliente', 'Aggiungi', 'LINGUE_IT', '1.250,50')
  await expect(page.getByRole('dialog')).toHaveCount(0)
  expect((await readClient(request, 'LINGUE_IT'))?.hourlyRateCents).toBe(125050)

  await submitClient(page, 'Nuovo cliente', 'Aggiungi', 'LINGUE_IT_DUBBIO', '1.200')
  await expect(page.getByText('Numero non valido o ambiguo: scrivi per esempio 1250,50 oppure 1.250,50.')).toBeVisible()
  await expect(page.getByRole('dialog')).toBeVisible()
  expect(await readClient(request, 'LINGUE_IT_DUBBIO')).toBeUndefined()
  expect(await sameDocument(page)).toBe(true)
  expect(errors).toEqual([])
})

test('il Paese «nessuno» toglie le festività dal calendario e «IT» le rimette', async ({ page, request }) => {
  // Martedì 8 dicembre 2026, Immacolata.
  const errors = await openCalendar(page, '2026-12-08')
  await expect(page.locator('.holiday-name[data-holiday="2026-12-08"]')).toHaveText('Immacolata')

  await page.getByRole('menuitem', { name: 'Impostazioni', exact: true }).click()
  await chooseSetting(page, '#settings-country', 'none')
  expect(await (await request.get('/api/holidays?from=2026-12-01&to=2026-12-31')).json()).toEqual([])
  await page.getByRole('menuitem', { name: 'Calendario', exact: true }).click()
  await page.locator('[data-date]').first().waitFor()
  await expect(page.locator('.holiday-name')).toHaveCount(0)
  await expect(page.locator('[data-date="2026-12-08"]').last()).not.toHaveClass(/\bholiday\b/)

  await page.getByRole('menuitem', { name: 'Impostazioni', exact: true }).click()
  await chooseSetting(page, '#settings-country', 'IT')
  await page.getByRole('menuitem', { name: 'Calendario', exact: true }).click()
  await expect(page.locator('.holiday-name[data-holiday="2026-12-08"]')).toHaveText('Immacolata')
  await expect(page.locator('[data-date="2026-12-08"]').last()).toHaveClass(/\bholiday\b/)
  expect(await sameDocument(page)).toBe(true)
  expect(errors).toEqual([])
})

test('un cambio di lingua fatto da fuori, con l\'API o con l\'MCP, arriva alla pagina aperta senza ricaricarla', async ({ page, request }) => {
  const errors = await openCalendar(page, WEEK)
  await expect(page.locator('.toolbar-title')).toHaveText('30 marzo – 3 aprile 2026')

  await saveSettings(request, { language: 'en' })
  await expect(page.locator('.toolbar-title')).toHaveText('30 March – 3 April 2026')
  await expect(page.getByRole('menuitem', { name: 'Calendar', exact: true })).toBeVisible()

  expect(await mcp(request, 'update_settings', { language: 'it' })).toMatchObject({ language: 'it', country: 'IT' })
  await expect(page.locator('.toolbar-title')).toHaveText('30 marzo – 3 aprile 2026')
  await expect(page.getByRole('menuitem', { name: 'Calendario', exact: true })).toBeVisible()
  expect(await sameDocument(page)).toBe(true)
  expect(errors).toEqual([])
})

test('il manifest dell\'app è nella lingua scelta', async ({ request }) => {
  const read = async () => {
    const response = await request.get('/manifest.webmanifest')
    expect(response.ok()).toBeTruthy()
    expect(response.headers()['content-type']).toContain('application/manifest+json')
    return response.json()
  }
  expect(await read()).toMatchObject({ name: 'Oroclocco', lang: 'it', description: 'Registro delle ore' })
  await saveSettings(request, { language: 'en' })
  expect(await read()).toMatchObject({ name: 'Oroclocco', lang: 'en', description: 'Hours log' })
})
