// Prove della pagina «Progetti» in un browser vero: gli stessi progetti nelle tre viste (Settimane, Elenco, Fasi) e
// l'ultima vista ricordata dopo il ricaricamento; la banda di dettaglio che resta aperta cambiando progetto e si chiude con
// Esc, anche con il fuoco su una tendina chiusa; fase e cliente salvati dalla banda; il cambio di cliente rifiutato per un
// progetto con voci fatturate (409), la derivazione dal pulsante e lo stesso rifiuto in «Anagrafica progetti»; un cambio
// fallito per altri motivi che non offre la derivazione; il cliente archiviato che resta nella tendina; il filtro per
// fatturazione con i totali del servizio, ore macchina e ore uomo mai sommate; una modifica arrivata dall'MCP che compare
// senza ricaricare, con la banda aperta; l'attenuazione dei progetti
// fermi; vista, filtro e legenda su una riga a 1280 px; nessuno scorrimento di lato a 400 px.
// La pagina calcola le età dal «oggi» del servizio, che è quello vero: le voci si mettono in giorni relativi a oggi. Ogni
// prova crea clienti e progetti propri (codici PRG…), perché il database è condiviso per tutta l'esecuzione.
import { expect, test, type APIRequestContext, type Page } from '@playwright/test'

interface Saved { id: number }
interface SavedProject { id: number; name: string; clientId: number | null; phase: string | null }
interface Overview { machineTotalHours: number[]; humanTotalHours: number[]; projects: { name: string }[] }

declare global {
  interface Window { overviewLiveReady?: boolean; overviewSameDocument?: boolean }
}

/** Giorno di oggi nel fuso dell'utente, spostato di alcuni giorni (AAAA-MM-GG). */
function dayFromToday(days: number): string {
  const today = new Intl.DateTimeFormat('en-CA', { timeZone: 'Europe/Rome' }).format(new Date())
  const moved = new Date(`${today}T00:00:00Z`)
  moved.setUTCDate(moved.getUTCDate() + days)
  return moved.toISOString().slice(0, 10)
}

/** Ore decimali in ore e minuti, come la pagina. */
function hm(hours: number): string {
  const minutes = Math.round(hours * 60)
  return `${Math.floor(minutes / 60)}:${String(minutes % 60).padStart(2, '0')}`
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

/** Legge dall'API il progetto con il codice indicato, archiviati compresi. */
async function readProject(request: APIRequestContext, name: string): Promise<SavedProject> {
  const projects = await (await request.get('/api/projects?includeArchived=true')).json() as SavedProject[]
  const found = projects.find((project) => project.name === name)
  expect(found, `progetto ${name}`).toBeDefined()
  return found!
}

/** Cliente nuovo; restituisce il suo id. */
const addClient = async (request: APIRequestContext, name: string) => (await post<Saved>(request, '/api/clients', { name })).id

/** Progetto nuovo del cliente indicato, con i campi aggiuntivi; restituisce il suo id. */
const addProject = async (request: APIRequestContext, name: string, clientId: number, extra: object = {}) =>
  (await post<Saved>(request, '/api/projects', { name, clientId, ...extra })).id

/** Voce di un'ora del progetto nel giorno indicato. */
const addEntry = (request: APIRequestContext, projectId: number, day: string, billable = true) =>
  post(request, '/api/entries', { description: 'lavoro', projectId, billable, start: `${day}T09:00`, end: `${day}T10:00` })

/**
 * Apre l'applicazione, passa alla pagina «Progetti» dal menu e aspetta la connessione dal vivo (primo «ping» del
 * servizio); lascia un segno che una ricarica cancellerebbe. Raccoglie gli errori della pagina.
 */
async function openOverview(page: Page): Promise<string[]> {
  const errors: string[] = []
  page.on('pageerror', (error) => errors.push(error.message))
  page.on('console', (message) => { if (message.type() === 'error') errors.push(message.text()) })
  await page.addInitScript(() => {
    const Original = window.EventSource
    window.EventSource = class extends Original {
      constructor(url: string | URL, init?: EventSourceInit) {
        super(url, init)
        this.addEventListener('ping', () => { window.overviewLiveReady = true })
      }
    }
  })
  await page.goto('/')
  await page.waitForFunction(() => window.overviewLiveReady === true)
  await goToOverview(page)
  await page.evaluate(() => { window.overviewSameDocument = true })
  return errors
}

/** Passa alla pagina «Progetti» dal menu (sullo schermo stretto lo apre prima) e aspetta i progetti. */
async function goToOverview(page: Page): Promise<void> {
  const item = page.getByRole('menuitem', { name: 'Progetti', exact: true })
  if (!(await item.isVisible())) await page.getByRole('button', { name: 'Menu', exact: true }).click()
  await item.click()
  await expect(page.getByRole('heading', { name: 'Progetti', exact: true })).toBeVisible()
  await page.locator('[data-overview-project]').first().waitFor()
}

const chooseView = (page: Page, label: string) => page.locator('[data-overview-views]').getByRole('button', { name: label }).click()
const chooseBilling = (page: Page, label: string) => page.locator('[data-overview-billing]').getByRole('button', { name: label, exact: true }).click()
const project = (page: Page, name: string) => page.locator(`[data-overview-project="${name}"]`)
const band = (page: Page) => page.locator('[data-project-band]')

/** Codici dei progetti mostrati dalla vista corrente, in ordine alfabetico. */
const shownProjects = (page: Page) =>
  page.locator('[data-overview-project]').evaluateAll((elements) => elements.map((element) => element.getAttribute('data-overview-project')).sort())

const scrollsSideways = (page: Page) =>
  page.evaluate(() => document.documentElement.scrollWidth > document.documentElement.clientWidth)

/** Sceglie un valore in una tendina di OpenVue della banda. */
async function pick(page: Page, inputId: string, option: string): Promise<void> {
  await page.locator(`#${inputId}`).click()
  await page.getByRole('option', { name: option, exact: true }).click()
}

test('le tre viste mostrano gli stessi progetti e l\'ultima vista resta dopo il ricaricamento', async ({ page, request }) => {
  const client = await addClient(request, 'PRGVISTE')
  await addEntry(request, await addProject(request, 'PRGV_A', client), dayFromToday(-1))
  await addProject(request, 'PRGV_B', client)
  const errors = await openOverview(page)

  await chooseView(page, 'Settimane')
  await expect(page.locator('[data-overview-weeks]')).toBeVisible()
  const inWeeks = await shownProjects(page)
  expect(inWeeks).toContain('PRGV_A')
  expect(inWeeks).toContain('PRGV_B')
  await chooseView(page, 'Elenco')
  await expect(page.locator('[data-overview-list]')).toBeVisible()
  expect(await shownProjects(page)).toEqual(inWeeks)
  await chooseView(page, 'Fasi')
  await expect(page.locator('[data-overview-phases]')).toBeVisible()
  expect(await shownProjects(page)).toEqual(inWeeks)
  // Senza fase, i due progetti stanno nella colonna «Fase da assegnare».
  await expect(page.locator('[data-phase-column="NONE"] [data-overview-project="PRGV_B"]')).toBeVisible()

  await page.reload()
  await goToOverview(page)
  await expect(page.locator('[data-overview-phases]')).toBeVisible()
  await expect(page.locator('[data-overview-views]').getByRole('button', { name: 'Fasi' })).toHaveAttribute('aria-pressed', 'true')
  await chooseView(page, 'Settimane')
  expect(errors).toEqual([])
})

test('la banda resta aperta cambiando progetto, in ogni vista, e si chiude con Esc', async ({ page, request }) => {
  const client = await addClient(request, 'PRGBANDA')
  await addEntry(request, await addProject(request, 'PRGB_UNO', client, { fullName: 'Primo progetto' }), dayFromToday(0))
  await addProject(request, 'PRGB_DUE', client, { fullName: 'Secondo progetto' })
  const errors = await openOverview(page)
  await chooseView(page, 'Settimane')

  await project(page, 'PRGB_UNO').click()
  await expect(band(page).locator('[data-band-title]')).toHaveText('Primo progetto')
  await expect(project(page, 'PRGB_UNO')).toHaveClass(/selected/)
  await project(page, 'PRGB_DUE').click()
  await expect(band(page).locator('[data-band-title]')).toHaveText('Secondo progetto')
  await expect(project(page, 'PRGB_UNO')).not.toHaveClass(/selected/)

  // Cambiando vista la banda resta sullo stesso progetto.
  await chooseView(page, 'Elenco')
  await expect(band(page).locator('[data-band-title]')).toHaveText('Secondo progetto')
  await project(page, 'PRGB_UNO').click()
  await expect(band(page).locator('[data-band-title]')).toHaveText('Primo progetto')

  await page.keyboard.press('Escape')
  await expect(band(page)).toHaveCount(0)

  // Esc chiude la banda anche con il fuoco sulla tendina della fase appena usata, che da chiusa lo fermerebbe.
  await project(page, 'PRGB_UNO').click()
  await pick(page, 'band-phase', 'Idea')
  await expect(page.locator('#band-phase')).toBeFocused()
  await page.keyboard.press('Escape')
  await expect(band(page)).toHaveCount(0)

  // Con la tendina aperta Esc chiude solo la tendina; il secondo Esc chiude la banda.
  await project(page, 'PRGB_UNO').click()
  await page.locator('#band-phase').click()
  await expect(page.getByRole('listbox')).toBeVisible()
  await page.keyboard.press('Escape')
  await expect(page.getByRole('listbox')).toHaveCount(0)
  await expect(band(page)).toBeVisible()
  await page.keyboard.press('Escape')
  await expect(band(page)).toHaveCount(0)
  expect(errors).toEqual([])
})

test('fase e cliente si salvano dalla banda appena scelti', async ({ page, request }) => {
  const client = await addClient(request, 'PRGFASE')
  const newClient = await addClient(request, 'PRGFASE_NUOVO')
  await addProject(request, 'PRGF_SITO', client)
  const errors = await openOverview(page)
  await chooseView(page, 'Settimane')

  await project(page, 'PRGF_SITO').click()
  await pick(page, 'band-phase', 'In sviluppo')
  await expect.poll(async () => (await readProject(request, 'PRGF_SITO')).phase).toBe('DEVELOPMENT')
  await expect(project(page, 'PRGF_SITO')).toContainText('In sviluppo')

  await pick(page, 'band-client', 'PRGFASE_NUOVO')
  await expect.poll(async () => (await readProject(request, 'PRGF_SITO')).clientId).toBe(newClient)
  expect((await readProject(request, 'PRGF_SITO')).phase).toBe('DEVELOPMENT')
  await expect(page.locator('#band-client')).toHaveText('PRGFASE_NUOVO')
  await expect(page.locator('[data-band-refused]')).toHaveCount(0)

  // Nella vista Fasi il progetto sta nella colonna della sua fase; la fase tolta lo riporta in «Fase da assegnare».
  await chooseView(page, 'Fasi')
  await expect(page.locator('[data-phase-column="DEVELOPMENT"] [data-overview-project="PRGF_SITO"]')).toBeVisible()
  await band(page).locator('.p-select:has(#band-phase) [data-pc-section="clearicon"]').click()
  await expect.poll(async () => (await readProject(request, 'PRGF_SITO')).phase).toBeNull()
  await expect(page.locator('[data-phase-column="NONE"] [data-overview-project="PRGF_SITO"]')).toBeVisible()
  await chooseView(page, 'Settimane')
  expect(errors).toEqual([])
})

test('un progetto con voci fatturate non cambia cliente: si deriva un progetto nuovo, e lo stesso rifiuto vale in «Anagrafica progetti»', async ({ page, request }) => {
  const client = await addClient(request, 'PRGFATT')
  const newClient = await addClient(request, 'PRGFATT_NUOVO')
  const id = await addProject(request, 'PRGX_APP', client, { hourlyRateCents: 5000, billable: true })
  await addEntry(request, id, '2024-02-05')
  const invoiced = await request.post('/api/export/file', {
    data: { clientId: client, billable: 'billable', invoiced: 'uninvoiced', from: '2024-02-01', to: '2024-02-29', forInvoice: true, invoicedOn: '2024-02-29' },
  })
  expect(invoiced.ok()).toBeTruthy()

  // L'API distingue questo rifiuto (409) dalle altre regole violate (400), con il messaggio del servizio.
  const conflict = await request.patch(`/api/projects/${id}`, { data: { clientId: newClient } })
  expect(conflict.status()).toBe(409)
  expect((await conflict.json()).message).toContain('non può cambiare cliente')
  expect((await request.patch(`/api/projects/${id}`, { data: { clientId: 999999 } })).status()).toBe(400)

  const errors = await openOverview(page)
  await chooseView(page, 'Settimane')
  await project(page, 'PRGX_APP').click()
  const refused = page.locator('[data-band-refused]')

  // Togliere il cliente è rifiutato allo stesso modo, ma senza cliente non si deriva: una riga lo dice, nessun pulsante.
  await band(page).locator('.p-select:has(#band-client) [data-pc-section="clearicon"]').click()
  await expect(refused).toContainText('non può cambiare cliente')
  await expect(refused.locator('[data-band-derive-needs-client]')).toHaveText('Per derivare un progetto nuovo scegli un cliente.')
  await expect(refused.getByRole('button', { name: 'Deriva un progetto nuovo' })).toHaveCount(0)
  await expect(page.locator('#band-client')).toHaveText('PRGFATT')

  await pick(page, 'band-client', 'PRGFATT_NUOVO')
  await expect(refused).toContainText('non può cambiare cliente')
  await expect(refused.locator('[data-band-derive-needs-client]')).toHaveCount(0)
  expect((await readProject(request, 'PRGX_APP')).clientId).toBe(client)
  await expect(page.locator('#band-client')).toHaveText('PRGFATT')

  await refused.getByRole('button', { name: 'Deriva un progetto nuovo' }).click()
  await expect(page.locator('#band-derive-name')).toHaveValue('PRGX_APP2')
  await refused.getByRole('button', { name: 'Deriva', exact: true }).click()
  await expect(band(page).locator('[data-band-title]')).toHaveText('PRGX_APP2')
  const derived = await readProject(request, 'PRGX_APP2')
  const old = await readProject(request, 'PRGX_APP')
  expect(derived.clientId).toBe(newClient)
  expect(old.phase).toBe('CLOSED')
  expect(old.clientId).toBe(client)
  for (const view of ['Settimane', 'Elenco', 'Fasi']) {
    await chooseView(page, view)
    await expect(project(page, 'PRGX_APP2')).toBeVisible()
  }
  await expect(page.locator('[data-phase-column="CLOSED"] [data-overview-project="PRGX_APP"]')).toBeVisible()
  await chooseView(page, 'Settimane')

  // Stesso rifiuto, con il messaggio del servizio, dalla finestra di «Anagrafica progetti».
  await page.getByRole('menuitem', { name: 'Anagrafica progetti', exact: true }).click()
  await page.locator('[data-project="PRGX_APP"]').getByRole('button', { name: 'PRGX_APP', exact: true }).click()
  await page.locator('#project-client').click()
  await page.getByRole('option', { name: 'PRGFATT_NUOVO', exact: true }).click()
  await page.getByRole('button', { name: 'Salva' }).click()
  await expect(page.locator('.p-toast')).toContainText('non può cambiare cliente')
  await expect(page.getByRole('dialog')).toBeVisible()
  expect((await readProject(request, 'PRGX_APP')).clientId).toBe(client)
  // I rifiuti del servizio compaiono nella console del browser come risposte 409: sono attesi.
  expect(errors.filter((error) => !error.includes('409'))).toEqual([])
})

test('un cambio di cliente fallito per altri motivi non offre la derivazione e la tendina torna com\'era', async ({ page, request }) => {
  const client = await addClient(request, 'PRGERR')
  await addClient(request, 'PRGERR_NUOVO')
  await addProject(request, 'PRGE_RETE', client)
  const errors = await openOverview(page)
  await chooseView(page, 'Settimane')
  await project(page, 'PRGE_RETE').click()

  // Una regola violata qualsiasi (400): avviso con il messaggio, nessun riquadro del rifiuto.
  await page.route('**/api/projects/*', (route) => (route.request().method() === 'PATCH'
    ? route.fulfill({ status: 400, contentType: 'application/json', body: JSON.stringify({ message: 'Errore di prova' }) })
    : route.continue()))
  await pick(page, 'band-client', 'PRGERR_NUOVO')
  await expect(page.locator('.p-toast')).toContainText('Errore di prova')
  await expect(page.locator('[data-band-refused]')).toHaveCount(0)
  await expect(page.locator('#band-client')).toHaveText('PRGERR')

  // La rete che cade: lo stesso, con l'errore del browser.
  await page.unroute('**/api/projects/*')
  await page.route('**/api/projects/*', (route) => (route.request().method() === 'PATCH' ? route.abort() : route.continue()))
  await pick(page, 'band-client', 'PRGERR_NUOVO')
  await expect(page.locator('.p-toast')).toContainText('Failed to fetch')
  await expect(page.locator('[data-band-refused]')).toHaveCount(0)
  await expect(page.locator('#band-client')).toHaveText('PRGERR')
  await page.unroute('**/api/projects/*')
  expect((await readProject(request, 'PRGE_RETE')).clientId).toBe(client)
  expect(errors.filter((error) => !error.includes('400') && !error.includes('ERR_FAILED'))).toEqual([])
})

test('la banda mostra il cliente attuale anche se è archiviato', async ({ page, request }) => {
  const client = await addClient(request, 'PRGARCHIVIO')
  await addProject(request, 'PRGA_VECCHIO_CLIENTE', client)
  expect((await request.post(`/api/clients/${client}/archive`, { data: { archived: true } })).ok()).toBeTruthy()
  const errors = await openOverview(page)
  await chooseView(page, 'Settimane')
  await project(page, 'PRGA_VECCHIO_CLIENTE').click()
  await expect(page.locator('#band-client')).toHaveText('PRGARCHIVIO')
  await expect(page.locator('#band-client')).toHaveAttribute('aria-label', 'Cliente')
  await expect(page.locator('#band-phase')).toHaveAttribute('aria-label', 'Fase')
  expect(errors).toEqual([])
})

test('il filtro per fatturazione lascia i progetti della classe scelta, con i totali del servizio', async ({ page, request }) => {
  const client = await addClient(request, 'PRGCLASSI')
  const hourly = await addProject(request, 'PRGC_ORE', client, { billable: true })
  await addEntry(request, hourly, dayFromToday(-2))
  // Due ore macchina sullo stesso progetto, dalla sua cartella di lavoro: la riga e i totali non devono sommarle all'ora uomo.
  await post(request, '/api/machine-hours/folders', { folder: 'C:\\prove\\prgc-ore', projectId: hourly })
  const sessionDay = dayFromToday(-2)
  await post(request, '/api/machine-hours/sessions', {
    sessions: [{ sessionId: 'prgc-ore-1', folder: 'C:\\prove\\prgc-ore', gitBranch: 'main', intervals: [{ start: `${sessionDay}T07:00:00Z`, end: `${sessionDay}T09:00:00Z` }], scriptVersion: '1' }],
  })
  await addEntry(request, await addProject(request, 'PRGC_FORFAIT', client, { billable: true, billingType: 'FIXED', fixedAmountCents: 100000 }), dayFromToday(-3))
  await addEntry(request, await addProject(request, 'PRGC_GRATIS', client, { billable: false }), dayFromToday(-4), false)
  const errors = await openOverview(page)
  await chooseView(page, 'Settimane')

  for (const [label, billingClass, shown] of [
    ['A forfait', 'FIXED', 'PRGC_FORFAIT'],
    ['Non fatturabili', 'NOT_BILLABLE', 'PRGC_GRATIS'],
    ['A ore', 'HOURLY', 'PRGC_ORE'],
  ]) {
    await chooseBilling(page, label)
    await expect(project(page, shown)).toBeVisible()
    for (const other of ['PRGC_ORE', 'PRGC_FORFAIT', 'PRGC_GRATIS'].filter((name) => name !== shown)) await expect(project(page, other)).toHaveCount(0)
    const expected = await (await request.get(`/api/project-overview?billingClass=${billingClass}`)).json() as Overview
    await expect(page.locator('[data-overview-human]')).toHaveText(hm(expected.humanTotalHours.reduce((a, b) => a + b, 0)))
    await expect(page.locator('[data-overview-machine]')).toHaveText(hm(expected.machineTotalHours.reduce((a, b) => a + b, 0)))
    await expect(page.locator('[data-overview-count]')).toHaveText(expected.projects.length === 1 ? '1 progetto' : `${expected.projects.length} progetti`)
  }

  // Con il filtro «A ore»: il progetto mostra le sue 2 ore macchina, non 3; i totali di pagina sono le due serie distinte.
  const hourlyOverview = await (await request.get('/api/project-overview?billingClass=HOURLY')).json() as Overview
  const machine = hourlyOverview.machineTotalHours.reduce((a, b) => a + b, 0)
  const human = hourlyOverview.humanTotalHours.reduce((a, b) => a + b, 0)
  expect(machine).toBeGreaterThan(0)
  expect(human).toBeGreaterThan(0)
  await expect(project(page, 'PRGC_ORE').locator('[data-total]')).toHaveText('2:00')
  await expect(project(page, 'PRGC_ORE').locator('[data-source]')).toHaveText('ore macchina')
  await expect(page.locator('[data-overview-machine]')).toHaveText(hm(machine))
  await expect(page.locator('[data-overview-machine]')).not.toHaveText(hm(machine + human))
  await chooseBilling(page, 'Tutti')
  for (const name of ['PRGC_ORE', 'PRGC_FORFAIT', 'PRGC_GRATIS']) await expect(project(page, name)).toBeVisible()
  expect(errors).toEqual([])
})

test('una modifica dall\'MCP compare senza ricaricare e la banda aperta resta', async ({ page, request }) => {
  const client = await addClient(request, 'PRGVIVO')
  const id = await addProject(request, 'PRGL_LIVE', client)
  await addEntry(request, id, dayFromToday(-1))
  const errors = await openOverview(page)
  await chooseView(page, 'Settimane')
  await project(page, 'PRGL_LIVE').click()
  await expect(page.locator('[data-band-status]')).toHaveText('—')

  await mcp(request, 'update_project', { id, phase: 'BETA' })
  await mcp(request, 'record_project_status', { projectId: id, statusText: 'Pronto per la prova del cliente', nextStep: 'Installare in prova' })
  await expect(page.locator('[data-band-status]')).toHaveText('Pronto per la prova del cliente')
  await expect(page.locator('[data-band-next]')).toHaveText('→ Installare in prova')
  await expect(page.locator('[data-band-status-date]')).toContainText('oggi')
  await expect(page.locator('#band-phase')).toContainText('In beta')
  await expect(project(page, 'PRGL_LIVE')).toContainText('In beta')

  // Un progetto nuovo dall'MCP compare nella vista, e la banda resta sul suo progetto.
  await mcp(request, 'add_project', { name: 'PRGL_NUOVO', clientId: client })
  await expect(project(page, 'PRGL_NUOVO')).toBeVisible()
  await expect(band(page).locator('[data-band-title]')).toHaveText('PRGL_LIVE')

  // Una tendina aperta nella banda resta aperta alla rilettura; Esc chiude la tendina, non la banda.
  await page.locator('#band-client').click()
  const listbox = page.getByRole('listbox')
  await expect(listbox).toBeVisible()
  await mcp(request, 'add_project', { name: 'PRGL_ALTRO', clientId: client })
  await expect(project(page, 'PRGL_ALTRO')).toBeVisible()
  await expect(listbox).toBeVisible()
  await page.keyboard.press('Escape')
  await expect(listbox).toHaveCount(0)
  await expect(band(page)).toBeVisible()
  expect(await page.evaluate(() => window.overviewSameDocument)).toBe(true)
  expect(errors).toEqual([])
})

test('nella vista Settimane i progetti fermi da più tempo si attenuano per gradi', async ({ page, request }) => {
  const client = await addClient(request, 'PRGETA')
  await addEntry(request, await addProject(request, 'PRGE_OGGI', client), dayFromToday(0))
  await addEntry(request, await addProject(request, 'PRGE_DIECI', client), dayFromToday(-10))
  await addEntry(request, await addProject(request, 'PRGE_VECCHIO', client), dayFromToday(-90))
  await addProject(request, 'PRGE_MAI', client)
  const errors = await openOverview(page)
  await chooseView(page, 'Settimane')

  await expect(project(page, 'PRGE_OGGI')).toHaveAttribute('data-fade', '0')
  await expect(project(page, 'PRGE_DIECI')).toHaveAttribute('data-fade', '2')
  await expect(project(page, 'PRGE_VECCHIO')).toHaveAttribute('data-fade', '4')
  await expect(project(page, 'PRGE_MAI')).toHaveAttribute('data-fade', '4')
  await expect(project(page, 'PRGE_VECCHIO').locator('[data-days]')).toHaveText('2 mesi fa')
  await expect(project(page, 'PRGE_MAI').locator('[data-days]')).toHaveText('mai')

  const cellsOpacity = (name: string) => project(page, name).locator('.weeks-cells').evaluate((element) => Number(getComputedStyle(element).opacity))
  await page.mouse.move(0, 0)
  await expect.poll(() => cellsOpacity('PRGE_DIECI')).toBeLessThan(1)
  const recent = await cellsOpacity('PRGE_OGGI')
  const middle = await cellsOpacity('PRGE_DIECI')
  await expect.poll(() => cellsOpacity('PRGE_VECCHIO')).toBeLessThan(middle)
  expect(recent).toBe(1)
  expect(middle).toBeLessThan(recent)
  expect(errors).toEqual([])
})

test('a 1280 px vista, filtro e legenda stanno su una riga in ogni vista', async ({ page, request }) => {
  await addProject(request, 'PRGR_RIGA', await addClient(request, 'PRGRIGA'))
  await page.setViewportSize({ width: 1280, height: 800 })
  const errors = await openOverview(page)
  for (const view of ['Settimane', 'Elenco', 'Fasi']) {
    await chooseView(page, view)
    const filters = (await page.locator('[data-overview-filters]').boundingBox())!
    const views = (await page.locator('[data-overview-views]').boundingBox())!
    expect(filters.height, view).toBeLessThan(views.height + 8)
    expect(await scrollsSideways(page)).toBe(false)
  }
  await chooseView(page, 'Settimane')
  expect(errors).toEqual([])
})

test('a 400 px la pagina non scorre di lato in nessuna vista e la banda occupa tutta la larghezza', async ({ page, request }) => {
  const client = await addClient(request, 'PRGSTRETTO')
  await addEntry(request, await addProject(request, 'PRGS_TELEFONO', client, { fullName: 'Un nome di progetto piuttosto lungo per il telefono' }), dayFromToday(-1))
  await page.setViewportSize({ width: 400, height: 850 })
  const errors = await openOverview(page)
  for (const view of ['Settimane', 'Elenco', 'Fasi']) {
    await chooseView(page, view)
    await expect(project(page, 'PRGS_TELEFONO')).toBeVisible()
    expect(await scrollsSideways(page), view).toBe(false)
  }
  await chooseView(page, 'Settimane')
  await project(page, 'PRGS_TELEFONO').click()
  const box = (await band(page).boundingBox())!
  expect(box.x).toBe(0)
  expect(box.width).toBe(400)
  expect(await scrollsSideways(page)).toBe(false)
  await band(page).getByRole('button', { name: 'Chiudi il dettaglio' }).click()
  await expect(band(page)).toHaveCount(0)
  expect(errors).toEqual([])
})
