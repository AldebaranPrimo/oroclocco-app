// Prove della vista «Grafico» della pagina «Esportazione» in un browser vero: scelta «Tabella | Grafico», totali e un
// blocco per voce sugli stessi dati della tabella, nome e sigla del progetto in legenda e nel riquadro al passaggio,
// legenda che mette in evidenza un progetto, clic che apre la finestra
// della voce, voce fatturata che non si trascina, trascinamento su un altro giorno con «Annulla» e avviso di
// sovrapposizione, grafico solo per periodi fino a tre mesi.
// I dati si preparano dall'API e gli esiti si controllano leggendo l'API.
import { expect, test, type APIRequestContext, type Locator, type Page } from '@playwright/test'

// Ogni prova crea un cliente suo, con voci in un mese suo del 2024 di 31 giorni: il database è condiviso per tutta
// l'esecuzione e le altre prove usano il 2025 e il 2026.

interface Entry { id: number; start: string; end: string; invoicedOn: string | null }
interface Seed { client: string; alpha: string; beta: string; from: string; to: string; analysis: number; release: number; development: number; draft: number }

async function post<T>(request: APIRequestContext, path: string, data: object): Promise<T> {
  const response = await request.post(path, { data })
  expect(response.ok(), `${path}: ${await response.text()}`).toBeTruthy()
  return (await response.json()) as T
}

/**
 * Cliente con due progetti nel mese indicato (AAAA-MM): «_A» («Portale clienti») a 50 €/h con «analisi» il 6 dalle 9 alle
 * 11, «rilascio» il 6 dalle 14 alle 15 e «sviluppo» l'8 dalle 9 alle 12, già fatturata; «_B», senza denominazione
 * completa, con «bozza» il 7 dalle 10 alle 11:30, non fatturabile. In tutto 7:30, di cui 6:00 fatturabili, 300,00 €.
 */
async function seed(request: APIRequestContext, client: string, month: string): Promise<Seed> {
  const owner = await post<{ id: number }>(request, '/api/clients', { name: client })
  const alpha = await post<{ id: number }>(request, '/api/projects', {
    name: `${client}_A`, fullName: 'Portale clienti', clientId: owner.id, hourlyRateCents: 5000, billable: true,
  })
  const beta = await post<{ id: number }>(request, '/api/projects', { name: `${client}_B`, clientId: owner.id, billable: false })
  const add = (description: string, projectId: number, billable: boolean, day: string, start: string, end: string) =>
    post<{ id: number }>(request, '/api/entries', { description, projectId, billable, start: `${month}-${day}T${start}`, end: `${month}-${day}T${end}` })
  const analysis = await add('analisi', alpha.id, true, '06', '09:00', '11:00')
  const release = await add('rilascio', alpha.id, true, '06', '14:00', '15:00')
  const development = await add('sviluppo', alpha.id, true, '08', '09:00', '12:00')
  const draft = await add('bozza', beta.id, false, '07', '10:00', '11:30')
  const invoice = await request.post('/api/export/file', {
    data: { projectIds: [alpha.id], from: `${month}-08`, to: `${month}-08`, forInvoice: true, invoicedOn: `${month}-31` },
  })
  expect(invoice.ok(), `export/file: ${invoice.status()}`).toBeTruthy()
  return {
    client, alpha: `${client}_A`, beta: `${client}_B`, from: `${month}-01`, to: `${month}-31`,
    analysis: analysis.id, release: release.id, development: development.id, draft: draft.id,
  }
}

async function readEntry(request: APIRequestContext, data: Seed, id: number): Promise<Entry> {
  const entries = await (await request.get(`/api/entries?from=${data.from}&to=${data.to}`)).json() as Entry[]
  const found = entries.find((entry) => entry.id === id)
  expect(found, `voce ${id}`).toBeDefined()
  return found!
}

/** Raccoglie gli errori della pagina e apre il calendario, da cui partono tutte le prove. */
async function start(page: Page): Promise<string[]> {
  const errors: string[] = []
  page.on('pageerror', (error) => errors.push(error.message))
  page.on('console', (message) => { if (message.type() === 'error') errors.push(message.text()) })
  await page.goto('/')
  return errors
}

async function goTo(page: Page, label: string): Promise<void> {
  await page.getByRole('menuitem', { name: label, exact: true }).click()
  await expect(page.getByRole('heading', { name: label, exact: true })).toBeVisible()
}

async function choosePeriod(page: Page, from: string, to: string): Promise<void> {
  await page.getByRole('button', { name: 'Dal… al…' }).click()
  await page.locator('#billing-from').fill(from)
  await page.locator('#billing-to').fill(to)
}

/** Apre l'esportazione sul mese e sul cliente della prova, con tutte le ore e tutti gli stati, e passa al grafico. */
async function openChart(page: Page, data: Seed): Promise<void> {
  await goTo(page, 'Esportazione')
  await choosePeriod(page, data.from, data.to)
  await page.locator('#billing-client').click()
  await page.getByRole('option', { name: data.client, exact: true }).click()
  await page.locator('[aria-label="Ore"]').getByRole('button', { name: 'Tutte' }).click()
  await page.locator('[aria-label="Stato"]').getByRole('button', { name: 'Tutte' }).click()
  await expect(page.locator(`[data-project="${data.beta}"]`)).toBeVisible()
  await page.locator('[data-export-views]').getByRole('button', { name: 'Grafico' }).click()
  await expect(page.locator('[data-export-chart]')).toBeVisible()
}

const block = (page: Page, id: number): Locator => page.locator(`[data-chart-entry="${id}"]`)
const column = (page: Page, day: string): Locator => page.locator(`[data-chart-day="${day}"]`)

/**
 * Trascina con il mouse il blocco della voce sulla colonna del giorno indicato, a metà altezza. Prima porta il grafico
 * nella finestra, perché il mouse non arriva sui blocchi fuori dallo schermo, e aspetta che finestre e avvisi siano
 * spariti del tutto: finché ci sono, coprono i blocchi sotto di loro.
 */
async function dragTo(page: Page, id: number, day: string): Promise<void> {
  await expect(page.locator('.p-toast-message, .p-dialog-mask')).toHaveCount(0)
  await page.locator('.chart-area').scrollIntoViewIfNeeded()
  const from = (await block(page, id).boundingBox())!
  const to = (await column(page, day).boundingBox())!
  await page.mouse.move(from.x + from.width / 2, from.y + from.height / 2)
  await page.mouse.down()
  await page.mouse.move(from.x + from.width / 2 + 3, from.y + from.height / 2 + 6, { steps: 3 })
  await page.mouse.move(to.x + to.width / 2, to.y + to.height / 2, { steps: 12 })
  await page.mouse.up()
}

test('«Tabella | Grafico» sceglie la vista: il grafico ha gli stessi totali, un blocco per voce e la legenda in evidenza', async ({ page, request }) => {
  const data = await seed(request, 'Cliente Grafico', '2024-05')
  const errors = await start(page)
  await goTo(page, 'Esportazione')

  // Si parte dalla tabella.
  const views = page.locator('[data-export-views]')
  await expect(views.getByRole('button', { name: 'Tabella' })).toHaveAttribute('aria-pressed', 'true')
  await expect(page.locator('[data-export-chart]')).toHaveCount(0)

  await openChart(page, data)
  await expect(views.getByRole('button', { name: 'Grafico' })).toHaveAttribute('aria-pressed', 'true')
  await expect(page.locator('.billing-table')).toHaveCount(0)

  // Totali del servizio e pulsanti di esportazione che restano.
  await expect(page.locator('[data-chart-total]')).toHaveText('7:30')
  await expect(page.locator('[data-chart-billable]')).toHaveText('6:00')
  await expect(page.locator('[data-chart-amount]')).toHaveText('300,00 €')
  await expect(page.getByRole('button', { name: 'Scarica Excel' })).toBeVisible()

  // Una colonna per giorno del mese, un blocco per voce, nel giorno giusto e con i segni di fatturata e non fatturabile.
  await expect(page.locator('[data-chart-day]')).toHaveCount(31)
  await expect(page.locator('[data-chart-entry]')).toHaveCount(4)
  await expect(column(page, '2024-05-06').locator('[data-chart-entry]')).toHaveCount(2)
  await expect(block(page, data.development)).toHaveClass(/chart-invoiced/)
  await expect(block(page, data.development).locator('.chart-lock')).toBeVisible()
  await expect(block(page, data.draft)).toHaveClass(/chart-unbillable/)
  await expect(block(page, data.analysis)).toHaveAttribute('aria-label', /analisi/)
  await expect(page.locator('[data-chart-week]').first()).toBeVisible()

  // Le festività nazionali hanno il fondo e il giorno del calendario, con il nome al passaggio: mercoledì 1° maggio.
  await expect(column(page, '2024-05-01')).toHaveClass(/chart-holiday/)
  await expect(page.locator('[data-chart-label="2024-05-01"]')).toHaveAttribute('title', 'Festa del Lavoro')
  await expect(column(page, '2024-05-01')).toHaveAttribute('aria-label', /Festa del Lavoro/)
  await expect(column(page, '2024-05-02')).not.toHaveClass(/chart-holiday/)

  // Passando sopra un blocco si legge la voce, con il nome del progetto e la sua sigla.
  await block(page, data.analysis).hover()
  await expect(page.locator('[data-chart-tip]')).toContainText('analisi')
  await expect(page.locator('[data-chart-tip]')).toContainText('09:00–11:00')
  await expect(page.locator('[data-chart-tip] .chart-tip-project')).toContainText(`Portale clienti ${data.alpha} · ${data.client}`)

  // Nella legenda il nome del progetto e la sigla; senza denominazione completa la sola sigla.
  const alpha = page.locator(`[data-chart-project="${data.alpha}"]`)
  await expect(alpha.locator('[data-chart-legend-name]')).toContainText(`Portale clienti ${data.alpha}`)
  await expect(page.locator(`[data-chart-project="${data.beta}"] [data-chart-legend-name]`)).toContainText(data.beta)

  // La legenda mette in evidenza un progetto; un secondo clic torna a tutti.
  await expect(alpha).toContainText('300,00 €')
  await expect(page.locator(`[data-chart-project="${data.beta}"]`)).toContainText('non fatturabile')
  await alpha.click()
  await expect(alpha).toHaveAttribute('aria-pressed', 'true')
  await expect(block(page, data.draft)).toHaveClass(/chart-dim/)
  await expect(block(page, data.analysis)).not.toHaveClass(/chart-dim/)
  await alpha.click()
  await expect(block(page, data.draft)).not.toHaveClass(/chart-dim/)

  // Tornando alla tabella si vedono le stesse voci.
  await views.getByRole('button', { name: 'Tabella' }).click()
  await expect(page.locator(`[data-project="${data.alpha}"]`)).toContainText('300,00 €')
  expect(errors).toEqual([])
})

test('un clic sul blocco apre la finestra della voce; una voce fatturata si apre bloccata e non si trascina', async ({ page, request }) => {
  const data = await seed(request, 'Cliente Finestra', '2024-03')
  const errors = await start(page)
  await openChart(page, data)

  await block(page, data.analysis).click()
  await expect(page.getByRole('dialog')).toContainText('Voce di tempo')
  await expect(page.locator('#entry-description')).toHaveValue('analisi')
  await page.getByRole('button', { name: 'Annulla', exact: true }).click()
  await expect(page.getByRole('dialog')).toHaveCount(0)

  // Da tastiera: Invio sul blocco apre la stessa finestra.
  await block(page, data.release).focus()
  await page.keyboard.press('Enter')
  await expect(page.locator('#entry-description')).toHaveValue('rilascio')
  await page.getByRole('button', { name: 'Annulla', exact: true }).click()

  // La voce fatturata si apre in sola lettura.
  await block(page, data.development).click()
  await expect(page.getByText('Per modificarla annulla prima la fatturazione.')).toBeVisible()
  await page.getByRole('button', { name: 'Chiudi', exact: true }).click()

  // Trascinata, resta dov'è e un avviso lo spiega.
  await dragTo(page, data.development, '2024-03-11')
  await expect(page.getByText('Le voci fatturate non si spostano')).toBeVisible()
  await expect(column(page, '2024-03-08').locator(`[data-chart-entry="${data.development}"]`)).toHaveCount(1)
  expect((await readEntry(request, data, data.development)).start.slice(0, 16)).toBe('2024-03-08T09:00')
  await expect(page.getByRole('dialog')).toHaveCount(0)
  expect(errors).toEqual([])
})

test('trascinare un blocco su un altro giorno sposta la voce con lo stesso orario, e «Annulla» la riporta dov\'era', async ({ page, request }) => {
  const data = await seed(request, 'Cliente Trascina', '2024-07')
  const errors = await start(page)
  await openChart(page, data)

  // «rilascio» dal 6 al 9: stesso orario, nessuna sovrapposizione.
  await dragTo(page, data.release, '2024-07-09')
  const toast = page.locator('[data-chart-toast]')
  await expect(toast).toContainText('Voce spostata')
  await expect(toast).not.toContainText('sovrappone')
  await expect(column(page, '2024-07-09').locator(`[data-chart-entry="${data.release}"]`)).toHaveCount(1)
  let moved = await readEntry(request, data, data.release)
  expect([moved.start.slice(0, 16), moved.end.slice(0, 16)]).toEqual(['2024-07-09T14:00', '2024-07-09T15:00'])
  await expect(page.getByRole('dialog')).toHaveCount(0)

  await toast.getByRole('button', { name: 'Annulla' }).click()
  await expect(column(page, '2024-07-06').locator(`[data-chart-entry="${data.release}"]`)).toHaveCount(1)
  moved = await readEntry(request, data, data.release)
  expect([moved.start.slice(0, 16), moved.end.slice(0, 16)]).toEqual(['2024-07-06T14:00', '2024-07-06T15:00'])

  // «analisi» (9-11) sul 7, dove c'è «bozza» (10-11:30): si sposta, con l'avviso della sovrapposizione.
  await dragTo(page, data.analysis, '2024-07-07')
  await expect(toast).toContainText('si sovrappone')
  expect((await readEntry(request, data, data.analysis)).start.slice(0, 16)).toBe('2024-07-07T09:00')
  await expect(page.locator('[data-chart-total]')).toHaveText('7:30')
  expect(errors).toEqual([])
})

test('il grafico c\'è solo per periodi fino a tre mesi; la tabella non ha limiti', async ({ page, request }) => {
  const data = await seed(request, 'Cliente Limite', '2024-08')
  const errors = await start(page)
  await openChart(page, data)
  await expect(page.locator('[data-chart-entry]')).toHaveCount(4)

  // 92 giorni: c'è.
  await page.locator('#billing-from').fill('2024-06-01')
  await expect(page.locator('[data-chart-day]')).toHaveCount(92)

  // 93 giorni o «Tutto»: al posto del grafico la scritta, i totali restano.
  await page.locator('#billing-from').fill('2024-05-31')
  await expect(page.locator('[data-chart-limit]')).toContainText('fino a tre mesi')
  await expect(page.locator('[data-chart-day]')).toHaveCount(0)
  await page.getByRole('button', { name: 'Tutto', exact: true }).click()
  await expect(page.locator('[data-chart-limit]')).toBeVisible()
  await expect(page.locator('[data-chart-total]')).toBeVisible()

  // Un periodo senza voci: lo stato vuoto della tabella.
  await choosePeriod(page, '2024-09-01', '2024-09-30')
  await expect(page.locator('[data-chart-empty]')).toHaveText('Nessuna voce con questi filtri.')
  expect(errors).toEqual([])
})
