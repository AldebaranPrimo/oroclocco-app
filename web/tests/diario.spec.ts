// Prove della pagina «Diario» in un browser vero: invito a scegliere, scelta di cliente e progetto (archiviati in fondo),
// totali in alto, mesi aperti di partenza (il più recente e quelli con ore da fatturare), apertura e chiusura dei mesi e
// comando «apri tutti i mesi» / «chiudi i mesi già fatturati», filtro di stato, note interne, progetto affiancato, finestra
// della voce (fatturata bloccata), telefono senza scorrimento di lato, rilettura dal vivo che conserva i mesi aperti,
// progetto scelto senza cliente (il cliente si imposta da solo, i progetti senza cliente si raggiungono), descrizioni
// chiuse sulla prima riga con la freccetta e l'interruttore «Descrizioni complete».
// I dati si preparano dall'API e dall'MCP; ogni prova ha un cliente suo, con voci del 2018, che le altre prove non usano
// (il 2019 è delle ore macchina, che confrontano tutte le voci di un giorno).
import { expect, test, type APIRequestContext, type Page } from '@playwright/test'

declare global {
  interface Window { liveReady?: boolean }
}

async function post<T>(request: APIRequestContext, path: string, data: object): Promise<T> {
  const response = await request.post(path, { data })
  expect(response.ok(), `${path}: ${await response.text()}`).toBeTruthy()
  return (await response.json()) as T
}

async function mcp(request: APIRequestContext, name: string, args: Record<string, unknown>): Promise<void> {
  const response = await request.post('/mcp', {
    headers: { Accept: 'application/json, text/event-stream', 'Content-Type': 'application/json' },
    data: { jsonrpc: '2.0', id: 1, method: 'tools/call', params: { name, arguments: args } },
  })
  expect(response.ok()).toBeTruthy()
  expect(await response.text()).not.toContain('"isError":true')
}

interface Seed { client: string; clientId: number; alpha: string; beta: string; alphaId: number }

/**
 * Cliente a 50 €/h con due progetti, «_A» (Diario alfa) e «_B» (Diario beta). A: preventivo del 4 febbraio (1:00) e avvio
 * del 4 marzo (2:00), fatturati il 31 marzo con «FT 3/2018»; analisi dell'8 aprile (1:00, con nota interna) e telefonata
 * del 10 aprile (0:30) da fatturare; lettura del 6 maggio (1:30) non fatturabile. B: supporto del 9 aprile (0:30).
 */
async function seed(request: APIRequestContext, client: string): Promise<Seed> {
  const owner = await post<{ id: number }>(request, '/api/clients', { name: client, hourlyRateCents: 5000 })
  const alpha = await post<{ id: number }>(request, '/api/projects', { name: `${client}_A`, fullName: 'Diario alfa', clientId: owner.id, billable: true })
  const beta = await post<{ id: number }>(request, '/api/projects', { name: `${client}_B`, fullName: 'Diario beta', clientId: owner.id, billable: true })
  const entry = (projectId: number, description: string, start: string, end: string, extra: object = {}) =>
    post(request, '/api/entries', { description, projectId, billable: true, start, end, ...extra })
  await entry(alpha.id, 'preventivo', '2018-02-04T09:00', '2018-02-04T10:00')
  await entry(alpha.id, 'avvio', '2018-03-04T09:00', '2018-03-04T11:00')
  await entry(alpha.id, 'analisi', '2018-04-08T10:00', '2018-04-08T11:00', { internalNote: 'nota segreta' })
  await entry(alpha.id, 'telefonata', '2018-04-10T14:00', '2018-04-10T14:30')
  await entry(alpha.id, 'lettura', '2018-05-06T14:00', '2018-05-06T15:30', { billable: false })
  await entry(beta.id, 'supporto', '2018-04-09T09:00', '2018-04-09T09:30')
  await mcp(request, 'mark_invoiced', { projectId: alpha.id, from: '2018-02-01', to: '2018-03-31', invoicedOn: '2018-03-31', invoiceReference: 'FT 3/2018', confirm: true })
  return { client, clientId: owner.id, alpha: `${client}_A`, beta: `${client}_B`, alphaId: alpha.id }
}

/**
 * Apre l'applicazione, raccoglie gli errori della pagina e segna su window quando la connessione dal vivo è pronta (primo
 * «ping» del servizio), poi passa al Diario dal menu laterale.
 */
async function openDiary(page: Page): Promise<string[]> {
  const errors: string[] = []
  page.on('pageerror', (error) => errors.push(error.message))
  page.on('console', (message) => { if (message.type() === 'error') errors.push(message.text()) })
  await page.addInitScript(() => {
    const Original = window.EventSource
    window.EventSource = class extends Original {
      constructor(url: string | URL, init?: EventSourceInit) {
        super(url, init)
        this.addEventListener('ping', () => { window.liveReady = true })
      }
    }
  })
  await page.goto('/')
  await page.getByRole('menuitem', { name: 'Diario', exact: true }).click()
  await expect(page.getByRole('heading', { name: 'Diario', exact: true })).toBeVisible()
  return errors
}

/** Sceglie il cliente e poi il progetto con l'etichetta indicata. */
async function choose(page: Page, client: string, project: string): Promise<void> {
  await page.locator('#diary-client').click()
  await page.getByRole('option', { name: client, exact: true }).click()
  await page.locator('#diary-project').click()
  await page.getByRole('option', { name: project, exact: true }).click()
  // La tendina si chiude con un'animazione: finché non è sparita, le sue scelte si confonderebbero con quelle della prossima.
  await expect(page.getByRole('option')).toHaveCount(0)
}

const month = (page: Page, key: string) => page.locator(`[data-month="${key}"]`)
const monthToggle = (page: Page, key: string) => month(page, key).locator('.diary-month-head button')

/** Verifica quali mesi sono aperti, nell'ordine in cui compaiono. */
async function expectOpenMonths(page: Page, expected: Record<string, boolean>): Promise<void> {
  for (const [key, open] of Object.entries(expected)) {
    await expect(monthToggle(page, key)).toHaveAttribute('aria-expanded', String(open))
  }
}

const scrollsSideways = (page: Page) => page.evaluate(() => document.documentElement.scrollWidth > document.documentElement.clientWidth)

test('si sceglie cliente e progetto, i mesi partono secondo la regola, si aprono, si filtrano e mostrano le note', async ({ page, request }) => {
  const data = await seed(request, 'CLDIA1')
  const archived = await post<{ id: number }>(request, '/api/projects', { name: 'CLDIA1_VECCHIO', clientId: data.clientId })
  await post(request, `/api/projects/${archived.id}/archive`, { archived: true })
  const errors = await openDiary(page)

  // Senza scelta la pagina invita a scegliere.
  await expect(page.locator('[data-diary-invite]')).toContainText('Scegli un progetto, o prima il cliente')

  // La tendina dei progetti ha tutti i progetti del cliente, l'archiviato in fondo.
  await page.locator('#diary-client').click()
  await page.getByRole('option', { name: data.client, exact: true }).click()
  await page.locator('#diary-project').click()
  await expect(page.getByRole('option')).toHaveText([`${data.alpha} — Diario alfa`, `${data.beta} — Diario beta`, 'CLDIA1_VECCHIO (archiviato)'])
  await page.getByRole('option', { name: `${data.alpha} — Diario alfa`, exact: true }).click()

  // Totali: 6:00 in tutto, 1:30 da fatturare per 75,00 €, 3:00 fatturate, 1:30 non fatturabili.
  await expect(page.locator('[data-total]')).toHaveText('6:00')
  await expect(page.locator('[data-to-invoice]')).toHaveText('1:30')
  await expect(page.locator('[data-to-invoice-amount]')).toHaveText('75,00 €')
  await expect(page.locator('[data-invoiced]')).toHaveText('3:00')
  await expect(page.locator('[data-not-billable]')).toHaveText('1:30')
  await expect(page.locator('[data-when]')).toContainText('prima voce il 4 feb 2018')

  // Dal più recente; aperti maggio (il più recente) e aprile (ore da fatturare), chiusi i mesi fatturati.
  expect(await page.locator('[data-month]').evaluateAll((items) => items.map((item) => item.getAttribute('data-month')))).toEqual(['2018-05', '2018-04', '2018-03', '2018-02'])
  await expectOpenMonths(page, { '2018-05': true, '2018-04': true, '2018-03': false, '2018-02': false })
  await expect(monthToggle(page, '2018-04').locator('.diary-month-name')).toContainText('aprile 2018')
  await expect(monthToggle(page, '2018-04').locator('.diary-month-name small')).toHaveText('2 voci')
  await expect(month(page, '2018-04').locator('[data-month-to-invoice]')).toHaveText('1:30 da fatturare · 75,00 €')
  await expect(month(page, '2018-03').locator('[data-entry]')).toHaveCount(0)

  // Le voci di aprile vanno dalla più recente, con giorno, orario, ore e stato.
  const april = month(page, '2018-04').locator('[data-entry]')
  await expect(april).toHaveCount(2)
  await expect(april.nth(0).locator('.diary-day')).toHaveText('mar10')
  await expect(april.nth(0)).toContainText('14:00–14:30')
  await expect(april.nth(0)).toContainText('telefonata')
  await expect(april.nth(0)).toContainText('0:30')
  await expect(april.nth(0)).toContainText('da fatturare')
  await expect(april.nth(1)).toContainText('analisi')
  await expect(month(page, '2018-05').locator('[data-entry]')).toContainText('non fatturabile')

  // Un mese chiuso si apre: la voce fatturata porta data e riferimento della fattura.
  await monthToggle(page, '2018-03').click()
  await expect(month(page, '2018-03').locator('[data-entry]')).toContainText('fatturata il 31 mar')
  await expect(month(page, '2018-03').locator('[data-entry]')).toContainText('fattura FT 3/2018')

  // «apri tutti i mesi», poi il ritorno alla partenza.
  const action = page.locator('[data-months-action]')
  await expect(action).toHaveText('apri tutti i mesi')
  await action.click()
  await expectOpenMonths(page, { '2018-05': true, '2018-04': true, '2018-03': true, '2018-02': true })
  await expect(action).toHaveText('chiudi i mesi già fatturati')
  await action.click()
  await expectOpenMonths(page, { '2018-05': true, '2018-04': true, '2018-03': false, '2018-02': false })

  // La nota interna si vede solo con l'interruttore.
  await expect(page.locator('[data-note]')).toHaveCount(0)
  await page.locator('label', { hasText: 'Note interne' }).click()
  await expect(page.locator('[data-note]')).toHaveText('nota segreta')

  // Filtro «Fatturate»: solo i mesi fatturati, il più recente aperto.
  await page.getByRole('button', { name: 'Fatturate', exact: true }).click()
  await expect(page.locator('[data-month]')).toHaveCount(2)
  await expectOpenMonths(page, { '2018-03': true, '2018-02': false })
  await expect(page.locator('[data-total]')).toHaveText('3:00')
  await expect(page.locator('[data-not-billable]')).toHaveCount(0)

  // Filtro «Da fatturare»: solo aprile.
  await page.getByRole('button', { name: 'Da fatturare', exact: true }).click()
  await expect(page.locator('[data-month]')).toHaveCount(1)
  await expect(page.locator('[data-to-invoice-amount]')).toHaveText('75,00 €')
  await expect(month(page, '2018-04').locator('[data-entry]')).toHaveCount(2)
  expect(errors).toEqual([])
})

test('si affianca un altro progetto, la voce si apre e si corregge, e sul telefono la pagina non scorre di lato', async ({ page, request }) => {
  const data = await seed(request, 'CLDIA2')
  const errors = await openDiary(page)
  await choose(page, data.client, `${data.alpha} — Diario alfa`)
  await expect(page.locator('[data-total]')).toHaveText('6:00')
  await expect(page.locator('[data-entry-project]')).toHaveCount(0)

  // Il progetto affiancato aggiunge le sue voci, e ogni voce dice di quale progetto è.
  await page.locator('[data-add-project]').click()
  await page.locator('#diary-extra').click()
  await page.getByRole('option', { name: `${data.beta} — Diario beta`, exact: true }).click()
  await expect(page.locator(`[data-extra="${data.beta}"]`)).toContainText('Diario beta')
  await expect(page.locator('[data-total]')).toHaveText('6:30')
  await expect(page.locator('[data-to-invoice-amount]')).toHaveText('100,00 €')
  const april = month(page, '2018-04').locator('[data-entry]')
  await expect(april).toHaveCount(3)
  await expect(april.nth(1)).toContainText('Diario beta')
  await expect(april.nth(1)).toContainText('supporto')
  await expect(april.nth(0).locator('[data-entry-project]')).toHaveText('Diario alfa')

  // Togliendolo si torna al progetto solo.
  await page.getByRole('button', { name: `Togli ${data.beta}` }).click()
  await expect(page.locator('[data-entry-project]')).toHaveCount(0)
  await expect(page.locator('[data-total]')).toHaveText('6:00')

  // Un clic sulla voce apre la sua finestra; dopo il salvataggio il diario si rilegge subito.
  await page.locator('[data-entry]', { hasText: 'telefonata' }).click()
  await expect(page.locator('#entry-description')).toHaveValue('telefonata')
  await page.locator('#entry-description').fill('telefonata con il cliente')
  await page.getByRole('button', { name: 'Salva' }).click()
  await expect(page.getByRole('dialog')).toHaveCount(0)
  await expect(month(page, '2018-04').locator('[data-entry]').nth(0)).toContainText('telefonata con il cliente')

  // Una voce fatturata si apre bloccata.
  await monthToggle(page, '2018-03').click()
  await page.locator('[data-entry]', { hasText: 'avvio' }).click()
  await expect(page.locator('.dialog-invoiced')).toContainText('FT 3/2018')
  await expect(page.locator('#entry-description')).toBeDisabled()
  await page.getByRole('dialog').locator('.p-dialog-footer').getByRole('button', { name: 'Chiudi' }).click()
  await expect(page.getByRole('dialog')).toHaveCount(0)

  // Sul telefono, a menu chiuso, la riga va su più righe e la pagina non scorre di lato.
  await page.getByRole('button', { name: 'Menu', exact: true }).click()
  await expect(page.locator('[data-app-menu]')).toBeHidden()
  await page.setViewportSize({ width: 400, height: 850 })
  await expect(page.locator('[data-entry]', { hasText: 'avvio' })).toBeVisible()
  expect(await scrollsSideways(page)).toBe(false)
  expect(errors).toEqual([])
})

test('alla rilettura dal vivo i mesi aperti o chiusi a mano restano, e i mesi nuovi seguono la regola di partenza', async ({ page, request }) => {
  const data = await seed(request, 'CLDIA3')
  const errors = await openDiary(page)
  await choose(page, data.client, `${data.alpha} — Diario alfa`)
  await expectOpenMonths(page, { '2018-05': true, '2018-04': true, '2018-03': false, '2018-02': false })
  await monthToggle(page, '2018-03').click()
  await monthToggle(page, '2018-05').click()
  await expectOpenMonths(page, { '2018-05': false, '2018-04': true, '2018-03': true, '2018-02': false })
  await page.waitForFunction(() => window.liveReady === true)

  // Da un'altra strada arrivano un mese nuovo più recente e uno più vecchio senza ore da fatturare.
  await post(request, '/api/entries', { description: 'collaudo', projectId: data.alphaId, billable: true, start: '2018-06-03T09:00', end: '2018-06-03T10:00' })
  await post(request, '/api/entries', { description: 'primo contatto', projectId: data.alphaId, billable: false, start: '2018-01-07T09:00', end: '2018-01-07T09:30' })
  await expect(month(page, '2018-06')).toBeVisible()
  await expect(month(page, '2018-01')).toBeVisible()
  await expect(page.locator('[data-total]')).toHaveText('7:30')
  await expectOpenMonths(page, { '2018-06': true, '2018-05': false, '2018-04': true, '2018-03': true, '2018-02': false, '2018-01': false })
  expect(errors).toEqual([])
})

/** Tendina di un campo, aperta e con il testo di ricerca indicato. */
async function search(page: Page, field: string, text: string): Promise<void> {
  await page.locator(field).click()
  await page.locator('.p-select-filter').fill(text)
}

test('il progetto si sceglie anche senza cliente: il cliente si imposta da solo, e i progetti senza cliente si raggiungono', async ({ page, request }) => {
  const data = await seed(request, 'CLDIA4')
  const loose = await post<{ id: number }>(request, '/api/projects', { name: 'CLDIA4_SENZA', fullName: 'Senza padrone', billable: true })
  await post(request, '/api/entries', { description: 'lavoretto', projectId: loose.id, billable: true, start: '2018-07-02T09:00', end: '2018-07-02T10:00' })
  const errors = await openDiary(page)
  await expect(page.locator('#diary-client')).toHaveText('Tutti i clienti')

  // Senza cliente la tendina ha tutti i progetti sotto il loro cliente, «Senza cliente» in fondo; la ricerca guarda anche il cliente.
  await search(page, '#diary-project', 'CLDIA4')
  await expect(page.getByRole('option')).toHaveText(['CLDIA4', `${data.alpha} — Diario alfa`, `${data.beta} — Diario beta`, 'Senza cliente', 'CLDIA4_SENZA — Senza padrone'])
  await page.getByRole('option', { name: `${data.alpha} — Diario alfa`, exact: true }).click()
  await expect(page.getByRole('option')).toHaveCount(0)

  // Il cliente si imposta da solo e la tendina dei progetti si restringe ai suoi.
  await expect(page.locator('#diary-client')).toHaveText(data.client)
  await expect(page.locator('[data-total]')).toHaveText('6:00')
  await page.locator('#diary-project').click()
  await expect(page.getByRole('option')).toHaveText([`${data.alpha} — Diario alfa`, `${data.beta} — Diario beta`])
  await page.keyboard.press('Escape')
  await expect(page.getByRole('option')).toHaveCount(0)

  // «Affianca» propone solo i progetti dello stesso cliente.
  await page.locator('[data-add-project]').click()
  await search(page, '#diary-extra', 'CLDIA4')
  await expect(page.getByRole('option')).toHaveText([`${data.beta} — Diario beta`])
  await page.keyboard.press('Escape')
  await expect(page.getByRole('option')).toHaveCount(0)

  // Togliendo il cliente si torna all'elenco completo, da cui si raggiunge il progetto senza cliente.
  await page.locator('.p-select:has(#diary-client) [data-pc-section="clearicon"]').click()
  await expect(page.locator('[data-diary-invite]')).toBeVisible()
  await search(page, '#diary-project', 'CLDIA4_SENZA')
  await expect(page.getByRole('option')).toHaveText(['Senza cliente', 'CLDIA4_SENZA — Senza padrone'])
  await page.getByRole('option', { name: 'CLDIA4_SENZA — Senza padrone', exact: true }).click()
  await expect(page.locator('[data-total]')).toHaveText('1:00')
  await expect(page.locator('[data-entry]')).toContainText('lavoretto')
  await expect(page.locator('#diary-client')).toHaveText('Tutti i clienti')
  expect(errors).toEqual([])
})

test('le descrizioni partono chiuse sulla prima riga, la freccetta ne apre una senza aprire la voce, l\'interruttore tutte', async ({ page, request }) => {
  const data = await seed(request, 'CLDIA5')
  const long = 'Revisione completa del modulo di fatturazione con le prove sul file del cliente '.repeat(6).trim()
  await post(request, '/api/entries', { description: long, projectId: data.alphaId, billable: true, start: '2018-04-12T09:00', end: '2018-04-12T10:00' })
  await post(request, '/api/entries', { description: 'riunione\ncon il cliente\nsul collaudo', projectId: data.alphaId, billable: true, start: '2018-04-11T09:00', end: '2018-04-11T10:00' })
  const errors = await openDiary(page)
  // La finestra della voce legge le attività all'apertura: una lettura dice che la finestra è stata aperta.
  const entryOpenings: string[] = []
  page.on('request', (sent) => { if (sent.url().includes('/api/tasks')) entryOpenings.push(sent.url()) })
  await choose(page, data.client, `${data.alpha} — Diario alfa`)
  const row = (text: string) => page.locator('[data-entry]', { hasText: text })
  const text = (label: string) => row(label).locator('[data-desc-text]')
  const toggle = (label: string) => row(label).locator('[data-desc-toggle]')

  // Di partenza tutte chiuse: la lunga troncata su una riga, di quella su più righe solo la prima; la corta senza freccetta.
  await expect(text('Revisione completa')).toHaveCSS('white-space', 'nowrap')
  expect(await text('Revisione completa').evaluate((element) => element.scrollWidth > element.clientWidth)).toBe(true)
  await expect(toggle('Revisione completa')).toHaveAttribute('aria-expanded', 'false')
  await expect(text('riunione')).toHaveText('riunione')
  await expect(toggle('riunione')).toHaveAttribute('aria-label', 'Apri la descrizione completa')
  await expect(toggle('telefonata')).toHaveCount(0)

  // La freccetta apre la descrizione senza aprire la finestra della voce; da tastiera la richiude.
  await toggle('riunione').click()
  await expect(text('riunione')).toContainText('sul collaudo')
  await expect(toggle('riunione')).toHaveAttribute('aria-expanded', 'true')
  await toggle('riunione').press('Enter')
  await expect(text('riunione')).toHaveText('riunione')
  await toggle('Revisione completa').click()
  await expect(text('Revisione completa')).toHaveCSS('white-space', 'pre-line')
  expect(await text('Revisione completa').evaluate((element) => element.clientHeight > 30)).toBe(true)

  // L'interruttore le apre tutte e le richiude tutte.
  const all = page.locator('label', { hasText: 'Descrizioni complete' })
  await all.click()
  await expect(text('riunione')).toContainText('sul collaudo')
  await expect(toggle('Revisione completa')).toHaveAttribute('aria-expanded', 'true')
  await all.click()
  await expect(text('riunione')).toHaveText('riunione')
  await expect(toggle('Revisione completa')).toHaveAttribute('aria-expanded', 'false')

  // Alla rilettura dal vivo una descrizione aperta resta aperta.
  await toggle('riunione').click()
  await page.waitForFunction(() => window.liveReady === true)
  await post(request, '/api/entries', { description: 'collaudo', projectId: data.alphaId, billable: true, start: '2018-06-03T09:00', end: '2018-06-03T10:00' })
  await expect(month(page, '2018-06')).toBeVisible()
  await expect(text('riunione')).toContainText('sul collaudo')
  expect(entryOpenings).toEqual([])

  // Cambiando progetto si riparte da tutte chiuse.
  await page.locator('#diary-project').click()
  await page.getByRole('option', { name: `${data.beta} — Diario beta`, exact: true }).click()
  await expect(page.locator('[data-entry]')).toHaveCount(1)
  await expect(page.locator('[data-entry]')).toContainText('supporto')
  await expect(page.getByRole('option')).toHaveCount(0)
  await page.locator('#diary-project').click()
  await page.getByRole('option', { name: `${data.alpha} — Diario alfa`, exact: true }).click()
  await expect(text('riunione')).toHaveText('riunione')

  // Il clic sul resto della riga apre la voce, come prima.
  await text('riunione').click()
  await expect(page.locator('#entry-description')).toHaveValue('riunione\ncon il cliente\nsul collaudo')
  expect(entryOpenings).toHaveLength(1)
  expect(errors).toEqual([])
})
