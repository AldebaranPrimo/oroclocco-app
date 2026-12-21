// Prove delle pagine «Esportazione», «Ore fatturate» e «Clienti» in un browser vero: anteprima con le spunte, file
// scaricato senza cambiare nulla, esportazione per fattura che segna le voci, riferimento aggiunto dopo e fatturazione
// annullata solo dalla finestra di conferma, conteggi divisi per anno con gli anni aperti che restano aperti alle riletture,
// tendine che propongono solo ciò che ha voci nel periodo, denominazione completa del cliente;
// tariffe: quella del cliente ereditata dai progetti senza una propria, il progetto che si sgancia e torna a ereditare,
// il forfait creato dalla pagina «Anagrafica progetti» e mostrato nell'anteprima senza importi e fuori dai totali; il cliente
// segnato «Cliente personale» e la casetta sui suoi progetti in «Clienti», «Anagrafica progetti» ed «Esportazione»; le etichette nel
// file, a richiesta; una riga per voce, dalla più recente con la sua data, e le date nel file a richiesta; persona di riferimento e denominazione completa indicate dall'anteprima; la finestra della voce
// aperta dall'anteprima.
// I dati si preparano dall'API e gli esiti si controllano leggendo l'API.
import { expect, test, type APIRequestContext, type Page } from '@playwright/test'

// Ogni prova crea un cliente suo, con voci in un mese suo del 2025: il database è condiviso per tutta l'esecuzione e le
// prove del calendario usano l'inizio del 2026.

interface Entry { id: number; invoicedOn: string | null; invoiceReference: string | null }
interface SavedProject {
  id: number
  name: string
  hourlyRateCents: number | null
  effectiveHourlyRateCents: number | null
  billingType: string
  fixedAmountCents: number | null
  fixedQuantity: number | null
  fixedUnit: string
  fixedDescription: string
}
interface Seed { client: string; clientId: number; alpha: string; beta: string; from: string; to: string }

async function post<T>(request: APIRequestContext, path: string, data: object): Promise<T> {
  const response = await request.post(path, { data })
  expect(response.ok(), `${path}: ${await response.text()}`).toBeTruthy()
  return (await response.json()) as T
}

/**
 * Cliente con due progetti fatturabili nel mese indicato (AAAA-MM): «_A», completo, a 50 €/h con 3 ore in due
 * descrizioni; «_B», senza denominazione completa né persona di riferimento, a 40 €/h con un'ora e mezza.
 * In tutto 4:30 e 210,00 €.
 */
async function seed(request: APIRequestContext, client: string, month: string): Promise<Seed> {
  const owner = await post<{ id: number }>(request, '/api/clients', { name: client })
  const alpha = await post<{ id: number }>(request, '/api/projects', {
    name: `${client}_A`, fullName: `Sito di ${client}`, contactPerson: 'Anna', clientId: owner.id, hourlyRateCents: 5000, billable: true,
  })
  const beta = await post<{ id: number }>(request, '/api/projects', { name: `${client}_B`, clientId: owner.id, hourlyRateCents: 4000, billable: true })
  await post(request, '/api/entries', { description: 'analisi', projectId: alpha.id, billable: true, start: `${month}-03T09:00`, end: `${month}-03T11:00` })
  await post(request, '/api/entries', { description: 'rilascio', projectId: alpha.id, billable: true, start: `${month}-04T09:00`, end: `${month}-04T10:00` })
  await post(request, '/api/entries', { description: 'verifiche', projectId: beta.id, billable: true, start: `${month}-05T14:00`, end: `${month}-05T15:30` })
  return { client, clientId: owner.id, alpha: `${client}_A`, beta: `${client}_B`, from: `${month}-01`, to: `${month}-28` }
}

/** Chiama uno strumento dell'MCP e restituisce il suo risultato; serve per ciò che l'API delle pagine non crea, come le etichette. */
async function mcp<T>(request: APIRequestContext, name: string, args: Record<string, unknown>): Promise<T> {
  const response = await request.post('/mcp', {
    headers: { Accept: 'application/json, text/event-stream', 'Content-Type': 'application/json' },
    data: { jsonrpc: '2.0', id: 1, method: 'tools/call', params: { name, arguments: args } },
  })
  expect(response.ok()).toBeTruthy()
  const text = await response.text()
  const payload = JSON.parse(text.split('\n').find((line) => line.startsWith('data: '))?.slice(6) ?? text)
  return JSON.parse(payload.result.content[0].text) as T
}

/** Esporta per fattura dall'API, come «Esporta per fattura…», le ore da fatturare del cliente e del mese della prova. */
async function invoiceByApi(request: APIRequestContext, data: Seed, invoicedOn: string): Promise<void> {
  const response = await request.post('/api/export/file', {
    data: { clientId: data.clientId, billable: 'billable', invoiced: 'uninvoiced', from: data.from, to: data.to, forInvoice: true, invoicedOn },
  })
  expect(response.ok(), `export/file: ${response.status()}`).toBeTruthy()
}

const readEntries = async (request: APIRequestContext, data: Seed): Promise<Entry[]> =>
  (await request.get(`/api/entries?from=${data.from}&to=${data.to}`)).json()

/** Legge dall'API il progetto con la sigla indicata, archiviati compresi. */
async function readProject(request: APIRequestContext, name: string): Promise<SavedProject> {
  const projects = await (await request.get('/api/projects?includeArchived=true')).json() as SavedProject[]
  const found = projects.find((project) => project.name === name)
  expect(found, `progetto ${name}`).toBeDefined()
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

/** Passa a un'altra pagina dal menu laterale, aperto di norma sullo schermo largo, e aspetta il suo titolo. */
async function goTo(page: Page, label: string): Promise<void> {
  await page.getByRole('menuitem', { name: label, exact: true }).click()
  await expect(page.getByRole('heading', { name: label, exact: true })).toBeVisible()
}

/**
 * Apre nelle «Ore fatturate» l'anno indicato, se è chiuso: all'arrivo è aperto solo il più recente, che dipende da ciò
 * che le altre prove hanno già fatturato nel database condiviso.
 */
async function showYear(page: Page, year: string): Promise<void> {
  const toggle = page.locator(`[data-year="${year}"]`).getByRole('button')
  await expect(toggle).toBeVisible()
  if ((await toggle.getAttribute('aria-expanded')) === 'false') await toggle.click()
  await expect(toggle).toHaveAttribute('aria-expanded', 'true')
}

/** Sceglie nell'esportazione il periodo con le date libere indicate. */
async function choosePeriod(page: Page, from: string, to: string): Promise<void> {
  await page.getByRole('button', { name: 'Dal… al…' }).click()
  await page.locator('#billing-from').fill(from)
  await page.locator('#billing-to').fill(to)
}

/**
 * Apre l'esportazione dal menu laterale e la limita al mese e al cliente della prova. Prima il periodo: la tendina dei
 * clienti propone solo quelli con voci nel periodo scelto.
 */
async function openExport(page: Page, data: Seed): Promise<void> {
  await goTo(page, 'Esportazione')
  await choosePeriod(page, data.from, data.to)
  await page.locator('#billing-client').click()
  await page.getByRole('option', { name: data.client, exact: true }).click()
  await expect(page.locator(`[data-project="${data.alpha}"]`)).toBeVisible()
  await expect(page.locator(`[data-project="${data.beta}"]`)).toBeVisible()
}

/** Apre l'esportazione limitata al periodo e al cliente indicati, prima il periodo come in openExport. */
async function openClientExport(page: Page, client: string, from: string, to: string): Promise<void> {
  await goTo(page, 'Esportazione')
  await choosePeriod(page, from, to)
  await page.locator('#billing-client').click()
  await page.getByRole('option', { name: client, exact: true }).click()
}

/** Esporta per fattura la selezione corrente, con la data e il riferimento indicati, e restituisce il file scaricato. */
async function exportForInvoice(page: Page, invoicedOn: string, reference?: string) {
  await page.getByRole('button', { name: 'Esporta per fattura…' }).click()
  await page.locator('#invoice-date').fill(invoicedOn)
  if (reference) await page.locator('#invoice-ref').fill(reference)
  const downloading = page.waitForEvent('download')
  await page.getByRole('button', { name: 'Esporta e segna' }).click()
  return downloading
}

test('l\'anteprima mostra i progetti e le spunte cambiano i totali della selezione', async ({ page, request }) => {
  const data = await seed(request, 'Cliente Anteprima', '2025-03')
  const errors = await start(page)
  await openExport(page, data)
  const alpha = page.locator(`[data-project="${data.alpha}"]`)
  const beta = page.locator(`[data-project="${data.beta}"]`)

  await expect(alpha).toContainText(`Sito di ${data.client}`)
  await expect(alpha).toContainText('Anna')
  await expect(alpha).toContainText('3:00')
  await expect(alpha).toContainText('50,00 €/h')
  await expect(alpha).toContainText('150,00 €')
  await expect(beta.locator('[data-add-contact]')).toContainText('da indicare')
  await expect(beta.locator('[data-add-full-name]')).toContainText('manca la denominazione completa')
  await expect(beta).not.toContainText('la persona di riferimento')
  await expect(page.locator('[data-selected-hours]')).toHaveText('4:30')
  await expect(page.locator('[data-selected-amount]')).toHaveText('210,00 €')

  await expect(page.locator('tr', { hasText: 'rilascio' })).toHaveCount(0)
  await alpha.getByRole('button', { name: `Descrizioni di ${data.alpha}` }).click()
  await expect(page.locator('tr', { hasText: 'rilascio' })).toContainText('1:00')

  await beta.getByRole('checkbox').uncheck()
  await expect(beta).toHaveClass(/excluded/)
  await expect(page.locator('[data-selected-hours]')).toHaveText('3:00')
  await expect(page.locator('[data-selected-amount]')).toHaveText('150,00 €')

  await page.locator(`[data-client="${data.client}"]`).getByRole('checkbox').check()
  await expect(page.locator('[data-selected-hours]')).toHaveText('4:30')
  expect(errors).toEqual([])
})

test('«Scarica Excel» dà il file e non segna nulla come fatturato', async ({ page, request }) => {
  const data = await seed(request, 'Cliente Scarico', '2025-04')
  const errors = await start(page)
  await openExport(page, data)
  const downloading = page.waitForEvent('download')
  await page.getByRole('button', { name: 'Scarica Excel' }).click()
  const file = await downloading
  expect(file.suggestedFilename()).toMatch(/\.xlsx$/)
  expect(await file.failure()).toBeNull()

  const entries = await readEntries(request, data)
  expect(entries).toHaveLength(3)
  expect(entries.every((entry) => entry.invoicedOn === null)).toBe(true)
  await expect(page.locator(`[data-project="${data.alpha}"]`)).toBeVisible()

  await goTo(page, 'Ore fatturate')
  await expect(page.locator('[data-invoice]', { hasText: data.client })).toHaveCount(0)
  expect(errors).toEqual([])
})

test('«Etichette nel file» mostra le etichette nelle descrizioni, lascia le spunte come sono e il file si scarica', async ({ page, request }) => {
  const data = await seed(request, 'Cliente Etichette', '2025-02')
  const tag = await mcp<{ id: number }>(request, 'add_tag', { name: 'CALL-PROVA-ETICHETTE' })
  const projects = await (await request.get('/api/projects')).json() as { id: number; name: string }[]
  const alphaId = projects.find((project) => project.name === data.alpha)!.id
  await post(request, '/api/entries', { description: 'analisi', projectId: alphaId, billable: true, tagIds: [tag.id], start: '2025-02-06T09:00', end: '2025-02-06T09:30' })
  const errors = await start(page)
  await openExport(page, data)
  const alpha = page.locator(`[data-project="${data.alpha}"]`)
  await alpha.getByRole('button', { name: `Descrizioni di ${data.alpha}` }).click()
  await page.locator(`[data-project="${data.beta}"]`).getByRole('checkbox').uncheck()

  // Le due voci «analisi» sono due righe, con o senza etichette; senza, le etichette non si vedono.
  await expect(page.locator('tr.billing-line', { hasText: 'analisi' })).toHaveCount(2)
  await expect(page.locator('[data-tags]')).toHaveCount(0)

  await page.locator('label', { hasText: 'Etichette nel file' }).click()
  const tagged = page.locator('tr.billing-line', { hasText: 'CALL-PROVA-ETICHETTE' })
  await expect(tagged).toContainText('analisi')
  await expect(tagged).toContainText('0:30')
  await expect(page.locator('tr.billing-line', { hasText: 'analisi' })).toHaveCount(2)
  await expect(page.locator(`[data-project="${data.beta}"]`)).toHaveClass(/excluded/)

  const downloading = page.waitForEvent('download')
  await page.getByRole('button', { name: 'Scarica Excel' }).click()
  expect(await (await downloading).failure()).toBeNull()
  expect(errors).toEqual([])
})

test('ogni voce è una riga, dalla più recente con la sua data, e «Date nel file» porta la data nel file', async ({ page, request }) => {
  const data = await seed(request, 'Cliente Date', '2024-07')
  // «analisi» ha voci di mercoledì 3 e di lunedì 8 luglio: sono due righe, prima e dopo «rilascio» di giovedì 4.
  await post(request, '/api/entries', { description: 'analisi', projectId: (await readProject(request, data.alpha)).id, billable: true, start: '2024-07-08T09:00', end: '2024-07-08T09:30' })
  const errors = await start(page)
  await openExport(page, data)
  await page.locator(`[data-project="${data.alpha}"]`).getByRole('button', { name: `Descrizioni di ${data.alpha}` }).click()

  await expect(page.getByRole('columnheader', { name: 'Data', exact: true })).toBeVisible()
  const lines = page.locator('tr.billing-line')
  await expect(lines).toHaveCount(3)
  await expect(lines.nth(0)).toContainText('analisi')
  await expect(lines.nth(0).locator('[data-line-date]')).toHaveText('lun 8 lug')
  await expect(lines.nth(1)).toContainText('rilascio')
  await expect(lines.nth(1).locator('[data-line-date]')).toHaveText('gio 4 lug')
  await expect(lines.nth(2)).toContainText('analisi')
  await expect(lines.nth(2).locator('[data-line-date]')).toHaveText('mer 3 lug')
  // Le righe non si aprono più in un elenco di voci: niente «+N giorni» né sotto-righe.
  await expect(page.locator('tr.billing-line', { hasText: 'giorn' })).toHaveCount(0)
  // Un clic sulla riga apre la finestra della sua voce.
  await lines.nth(0).locator('[data-open-line]').click()
  await expect(page.locator('#entry-date')).toHaveValue('2024-07-08')
  await page.getByRole('button', { name: 'Annulla' }).click()
  await expect(page.getByRole('dialog')).toHaveCount(0)

  // Sul telefono la colonna in più scorre dentro la tabella: la pagina non scorre di lato. Il menu, aperto sullo schermo
  // largo, si chiude prima di stringere la finestra, come lo si trova sul telefono.
  const wide = page.viewportSize()!
  await page.getByRole('button', { name: 'Menu', exact: true }).click()
  await expect(page.locator('[data-app-menu]')).toBeHidden()
  await page.setViewportSize({ width: 400, height: 850 })
  await expect(page.locator('[data-line-date]').first()).toBeVisible()
  expect(await page.evaluate(() => document.documentElement.scrollWidth > document.documentElement.clientWidth)).toBe(false)
  await page.setViewportSize(wide)

  // Di norma il file è senza date; con l'interruttore le chiedono sia la prova sia la fattura.
  const fileRequest = () => page.waitForRequest((sent) => sent.url().endsWith('/api/export/file'))
  let sending = fileRequest()
  let downloading = page.waitForEvent('download')
  await page.getByRole('button', { name: 'Scarica Excel' }).click()
  expect((await sending).postDataJSON()).toMatchObject({ includeDates: false })
  expect(await (await downloading).failure()).toBeNull()

  await page.locator('label', { hasText: 'Date nel file' }).click()
  sending = fileRequest()
  downloading = page.waitForEvent('download')
  await page.getByRole('button', { name: 'Scarica Excel' }).click()
  expect((await sending).postDataJSON()).toMatchObject({ includeDates: true })
  expect(await (await downloading).failure()).toBeNull()

  sending = fileRequest()
  const invoiced = await exportForInvoice(page, '2024-07-31')
  expect((await sending).postDataJSON()).toMatchObject({ includeDates: true, forInvoice: true })
  expect(await invoiced.failure()).toBeNull()
  expect(errors).toEqual([])
})

test('etichette e testo restringono l\'anteprima senza togliere il cliente scelto', async ({ page, request }) => {
  const data = await seed(request, 'Cliente Ricerca', '2025-01')
  const tag = await mcp<{ id: number }>(request, 'add_tag', { name: 'RICERCA-PROVA' })
  const projects = await (await request.get('/api/projects')).json() as { id: number; name: string }[]
  const betaId = projects.find((project) => project.name === data.beta)!.id
  await post(request, '/api/entries', { description: 'telefonata', projectId: betaId, billable: true, tagIds: [tag.id], start: '2025-01-07T09:00', end: '2025-01-07T09:30' })
  const errors = await start(page)
  await openExport(page, data)
  await expect(page.locator('[data-selected-hours]')).toHaveText('5:00')

  // Il campo della tendina è nascosto sotto la sua etichetta: si apre con un clic sul riquadro.
  await page.locator('.p-multiselect', { has: page.locator('#billing-tag-filter') }).click()
  await page.getByRole('option', { name: 'RICERCA-PROVA' }).click()
  await page.keyboard.press('Escape')
  await expect(page.locator(`[data-project="${data.alpha}"]`)).toHaveCount(0)
  await expect(page.locator('[data-selected-hours]')).toHaveText('0:30')

  // Un testo che non trova nulla svuota l'anteprima ma il cliente resta scelto.
  await page.locator('#billing-text').fill('nessuna-corrispondenza')
  await expect(page.locator('.billing-empty')).toBeVisible()
  await page.locator('#billing-text').fill('TELEF')
  await expect(page.locator('[data-selected-hours]')).toHaveText('0:30')
  await expect(page.locator('#billing-client')).toContainText(data.client)
  expect(errors).toEqual([])
})

test('«Esporta per fattura…» segna le voci del file, che passano fra le ore fatturate', async ({ page, request }) => {
  const data = await seed(request, 'Cliente Fattura', '2025-05')
  const errors = await start(page)
  await openExport(page, data)

  await page.getByRole('button', { name: 'Esporta per fattura…' }).click()
  const dialog = page.getByRole('dialog')
  await expect(dialog).toContainText('4:30')
  await expect(dialog).toContainText('210,00 €')
  // La data proposta è l'ultimo giorno del mese delle ore, non oggi.
  await expect(page.locator('#invoice-date')).toHaveValue('2025-05-31')
  await page.getByRole('button', { name: 'Annulla' }).click()

  const file = await exportForInvoice(page, '2025-05-31', 'FT 7/2025')
  expect(file.suggestedFilename()).toMatch(/\.xlsx$/)
  await expect(page.getByRole('alert').filter({ hasText: '«Ore fatturate»' })).toBeVisible()

  await expect(page.locator(`[data-project="${data.alpha}"]`)).toHaveCount(0)
  await expect(page.locator(`[data-project="${data.beta}"]`)).toHaveCount(0)

  await goTo(page, 'Ore fatturate')
  await showYear(page, '2025')
  const invoice = page.locator('[data-invoice="2025-05-31"]', { hasText: data.client })
  await expect(invoice).toContainText('31/05/2025')
  await expect(invoice).toContainText('FT 7/2025')
  await expect(invoice).toContainText('4:30')
  await expect(invoice).toContainText('210,00 €')

  const entries = await readEntries(request, data)
  expect(entries).toHaveLength(3)
  for (const entry of entries) {
    expect(entry.invoicedOn).toBe('2025-05-31')
    expect(entry.invoiceReference).toBe('FT 7/2025')
  }
  expect(errors).toEqual([])
})

test('il riferimento si aggiunge dopo e la fatturazione si annulla solo dalla finestra di conferma', async ({ page, request }) => {
  const data = await seed(request, 'Cliente Riferimento', '2025-06')
  const errors = await start(page)
  await openExport(page, data)
  await exportForInvoice(page, '2025-06-30')
  await expect(page.locator(`[data-project="${data.alpha}"]`)).toHaveCount(0)

  await goTo(page, 'Ore fatturate')
  await showYear(page, '2025')
  const invoice = page.locator('[data-invoice="2025-06-30"]', { hasText: data.client })
  await invoice.getByRole('button', { name: '+ aggiungi' }).click()
  await page.locator('#invoice-reference').fill('FT 9/2025')
  await page.getByRole('button', { name: 'Salva' }).click()
  await expect(invoice).toContainText('FT 9/2025')
  expect((await readEntries(request, data)).map((entry) => entry.invoiceReference)).toEqual(['FT 9/2025', 'FT 9/2025', 'FT 9/2025'])

  const clear = invoice.getByRole('button', { name: 'Annulla fatturazione', exact: true })
  await expect(clear).toHaveAttribute('title', 'Le ore tornano da fatturare e si possono di nuovo modificare')
  await clear.click()
  const confirmDialog = page.getByRole('dialog', { name: 'Annullare la fatturazione?' })
  await expect(confirmDialog).toContainText(
    'Le ore di questo conteggio (3 voci, 4:30 ore, 210,00 €, fatturate il 30/06/2025, fattura FT 9/2025) tornano da fatturare e si possono di nuovo modificare. Data e riferimento della fattura vengono cancellati.',
  )
  const keep = confirmDialog.getByRole('button', { name: 'Lascia com\'è', exact: true })
  await expect(keep).toBeFocused()

  // «Lascia com'è» chiude la finestra e non cambia nulla.
  await keep.click()
  await expect(confirmDialog).toHaveCount(0)
  await expect(invoice).toContainText('FT 9/2025')
  expect((await readEntries(request, data)).every((entry) => entry.invoicedOn === '2025-06-30')).toBe(true)

  await clear.click()
  await confirmDialog.getByRole('button', { name: 'Annulla fatturazione', exact: true }).click()
  await expect(confirmDialog).toHaveCount(0)
  await expect(invoice).toHaveCount(0)
  expect((await readEntries(request, data)).every((entry) => entry.invoicedOn === null)).toBe(true)

  await openExport(page, data)
  expect(errors).toEqual([])
})

test('le ore fatturate stanno sotto il loro anno con i totali dell\'anno, e un anno aperto resta aperto alle riletture', async ({ page, request }) => {
  // Anni propri di questa prova: i totali di un anno comprendono tutti i conteggi del database condiviso.
  const older = await seed(request, 'Cliente Anno Vecchio', '2022-04')
  const newer = await seed(request, 'Cliente Anno Nuovo', '2023-04')
  const newerBis = await seed(request, 'Cliente Anno Nuovo Bis', '2023-05')
  const arriving = await seed(request, 'Cliente Anno Arrivato', '2021-04')
  await invoiceByApi(request, older, '2022-04-30')
  await invoiceByApi(request, newer, '2023-04-30')
  await invoiceByApi(request, newerBis, '2023-05-31')
  const errors = await start(page)

  await goTo(page, 'Ore fatturate')
  await expect(page.getByText('I conteggi delle ore usati per le fatture, per anno.')).toBeVisible()
  const header2023 = page.locator('[data-year="2023"]')
  const header2022 = page.locator('[data-year="2022"]')
  await expect(header2023).toContainText('2 conteggi')
  await expect(header2023).toContainText('9:00')
  await expect(header2023).toContainText('420,00 €')
  await expect(header2022).toContainText('1 conteggio')
  await expect(header2022).toContainText('4:30')
  await expect(header2022).toContainText('210,00 €')

  // Dal più recente, che arriva aperto; gli altri chiusi.
  const years = await page.locator('[data-year]').evaluateAll((rows) => rows.map((row) => row.getAttribute('data-year') ?? ''))
  expect(years).toEqual([...years].sort().reverse())
  await expect(page.locator('[data-year]').first().getByRole('button')).toHaveAttribute('aria-expanded', 'true')
  await expect(header2022.getByRole('button')).toHaveAttribute('aria-expanded', 'false')
  await expect(page.locator('[data-invoice="2022-04-30"]')).toHaveCount(0)

  await showYear(page, '2023')
  await expect(page.locator('[data-invoice="2023-04-30"]', { hasText: newer.client })).toContainText('4:30')
  await expect(page.locator('[data-invoice="2023-05-31"]', { hasText: newerBis.client })).toContainText('210,00 €')

  await header2022.getByRole('button', { name: '2022' }).click()
  await expect(header2022.getByRole('button')).toHaveAttribute('aria-expanded', 'true')
  const row2022 = page.locator('[data-invoice="2022-04-30"]', { hasText: older.client })
  await expect(row2022).toContainText('30/04/2022')
  await expect(row2022).toContainText('210,00 €')

  // Un conteggio fatturato da fuori fa rileggere la pagina: il suo anno, nuovo e non il più recente, arriva chiuso,
  // e gli anni aperti restano aperti.
  await invoiceByApi(request, arriving, '2021-04-30')
  await expect(page.locator('[data-year="2021"]')).toContainText('1 conteggio')
  await expect(page.locator('[data-year="2021"]').getByRole('button')).toHaveAttribute('aria-expanded', 'false')
  await expect(page.locator('[data-invoice="2021-04-30"]')).toHaveCount(0)
  await expect(header2022.getByRole('button')).toHaveAttribute('aria-expanded', 'true')
  await expect(row2022).toBeVisible()
  await expect(header2023.getByRole('button')).toHaveAttribute('aria-expanded', 'true')
  expect(errors).toEqual([])
})

test('dall\'anteprima si indicano persona di riferimento e denominazione completa mancanti, e la riga si aggiorna subito', async ({ page, request }) => {
  const data = await seed(request, 'Cliente Completa', '2025-03')
  const errors = await start(page)
  await openExport(page, data)
  const beta = page.locator(`[data-project="${data.beta}"]`)

  await beta.locator('[data-add-contact]').click()
  await expect(page.getByRole('dialog')).toContainText(`Persona di riferimento — ${data.beta}`)
  await page.locator('#missing-value').fill('Martina')
  await page.getByRole('button', { name: 'Salva' }).click()
  await expect(beta).toContainText('Martina')
  await expect(beta.locator('[data-add-contact]')).toHaveCount(0)

  await beta.locator('[data-add-full-name]').click()
  await page.locator('#missing-value').fill('Gestionale del cliente')
  await page.getByRole('button', { name: 'Salva' }).click()
  await expect(beta).toContainText('Gestionale del cliente')
  await expect(beta).not.toContainText('manca')
  // Spunte intatte e dati salvati sul progetto.
  await expect(page.locator('[data-selected-hours]')).toHaveText('4:30')
  const saved = await (await request.get('/api/projects?includeArchived=true')).json() as { name: string; fullName: string; contactPerson: string }[]
  expect(saved.find((project) => project.name === data.beta)).toMatchObject({ fullName: 'Gestionale del cliente', contactPerson: 'Martina' })
  expect(errors).toEqual([])
})

test('dall\'anteprima si apre la finestra della voce: una voce si sposta su un altro progetto e la riga cambia subito', async ({ page, request }) => {
  const data = await seed(request, 'Cliente Sposta', '2024-06')
  await post(request, '/api/entries', { description: 'analisi', projectId: (await readProject(request, data.alpha)).id, billable: true, start: '2024-06-06T09:00', end: '2024-06-06T09:30' })
  const errors = await start(page)
  await openExport(page, data)
  const alpha = page.locator(`[data-project="${data.alpha}"]`)
  const beta = page.locator(`[data-project="${data.beta}"]`)
  await alpha.getByRole('button', { name: `Descrizioni di ${data.alpha}` }).click()

  // Un clic sulla descrizione apre la finestra della voce.
  await page.locator('[data-open-line]', { hasText: 'rilascio' }).click()
  await expect(page.getByRole('dialog')).toContainText('Voce di tempo')
  await expect(page.locator('#entry-description')).toHaveValue('rilascio')
  await page.locator('#entry-project').click()
  await page.getByRole('option', { name: data.beta, exact: true }).click()
  await page.getByRole('button', { name: 'Salva' }).click()
  await expect(page.getByRole('dialog')).toHaveCount(0)
  await expect(beta).toContainText('2:30')
  await expect(page.locator('[data-open-line]', { hasText: 'rilascio' })).toHaveCount(0)

  // Le due voci «analisi» sono due righe, dalla più recente, e ciascuna apre la sua voce.
  const analysis = page.locator('[data-open-line]', { hasText: 'analisi' })
  await expect(analysis).toHaveCount(2)
  await analysis.nth(0).click()
  await expect(page.locator('#entry-date')).toHaveValue('2024-06-06')
  await page.getByRole('button', { name: 'Annulla' }).click()
  await analysis.nth(1).click()
  await expect(page.locator('#entry-date')).toHaveValue('2024-06-03')
  await page.getByRole('button', { name: 'Annulla' }).click()

  const moved = (await (await request.get('/api/entries?from=2024-06-04&to=2024-06-04')).json() as { projectName: string }[])
  expect(moved.map((entry) => entry.projectName)).toEqual([data.beta])
  expect(errors).toEqual([])
})

test('la denominazione completa del cliente compare nell\'elenco e nella tendina dell\'esportazione', async ({ page, request }) => {
  const data = await seed(request, 'CLDEN', '2025-07')
  const fullName = 'Clienti Denominati S.r.l.'
  const errors = await start(page)

  await goTo(page, 'Clienti')
  const row = page.locator(`[data-client="${data.client}"]`)
  await expect(row).toContainText('da indicare')
  await row.getByRole('button', { name: data.client, exact: true }).click()
  await page.locator('#client-full-name').fill(fullName)
  await page.getByRole('button', { name: 'Salva' }).click()
  await expect(row).toContainText(fullName)
  await expect(row).not.toContainText('da indicare')

  await goTo(page, 'Esportazione')
  await choosePeriod(page, data.from, data.to)
  await page.locator('#billing-client').click()
  await page.getByRole('option', { name: `${data.client} — ${fullName}`, exact: true }).click()
  await expect(page.locator(`[data-client="${data.client}"]`)).toContainText(fullName)
  await expect(page.locator(`[data-project="${data.alpha}"]`)).toBeVisible()
  expect(errors).toEqual([])
})

test('la tendina dei clienti propone solo chi ha voci nel periodo scelto', async ({ page, request }) => {
  const present = await seed(request, 'Cliente Presente', '2025-08')
  const absent = await seed(request, 'Cliente Assente', '2025-09')
  const errors = await start(page)

  await goTo(page, 'Esportazione')
  // Dopo la prima data il periodo va da agosto a fine del mese scorso e comprende entrambi i clienti: l'assenza si
  // verifica quindi sulla risposta al periodo completo, non su una tendina ancora vuota.
  await choosePeriod(page, present.from, present.to)
  await page.locator('#billing-client').click()
  await expect(page.getByRole('option', { name: present.client, exact: true })).toBeVisible()
  await expect(page.getByRole('option', { name: absent.client, exact: true })).toHaveCount(0)
  await page.keyboard.press('Escape')

  // Prima la data finale: con l'inizio dopo la fine il periodo non sarebbe valido nemmeno per un attimo.
  await page.locator('#billing-to').fill(absent.to)
  await page.locator('#billing-from').fill(absent.from)
  await page.locator('#billing-client').click()
  await expect(page.getByRole('option', { name: absent.client, exact: true })).toBeVisible()
  await expect(page.getByRole('option', { name: present.client, exact: true })).toHaveCount(0)
  expect(errors).toEqual([])
})

test('la tariffa scritta sul cliente vale per il progetto senza tariffa propria, in elenco e nell\'esportazione', async ({ page, request }) => {
  const client = 'CLEREDITA'
  const name = `${client}_SITO`
  const owner = await post<{ id: number }>(request, '/api/clients', { name: client })
  const project = await post<{ id: number }>(request, '/api/projects', { name, fullName: 'Sito ereditato', contactPerson: 'Anna', clientId: owner.id, billable: true })
  await post(request, '/api/entries', { description: 'sviluppo', projectId: project.id, billable: true, start: '2025-10-06T09:00', end: '2025-10-06T11:00' })
  const errors = await start(page)

  await goTo(page, 'Clienti')
  const row = page.locator(`[data-client="${client}"]`)
  await expect(row.locator('[data-rate]')).toHaveText('')
  await row.getByRole('button', { name: client, exact: true }).click()
  await page.locator('#client-rate').fill('45')
  await page.getByRole('button', { name: 'Salva' }).click()
  await expect(row.locator('[data-rate]')).toHaveText('45,00 €/h')

  await goTo(page, 'Anagrafica progetti')
  await expect(page.locator(`[data-project="${name}"] [data-rate]`)).toHaveText('45,00 €/h (cliente)')

  await openClientExport(page, client, '2025-10-01', '2025-10-31')
  const exported = page.locator(`[data-project="${name}"]`)
  await expect(exported.locator('[data-rate]')).toHaveText('45,00 €/h (cliente)')
  await expect(exported.locator('[data-amount]')).toHaveText('90,00 €')
  await expect(exported).not.toContainText('manca')
  await expect(page.locator('[data-selected-amount]')).toHaveText('90,00 €')
  await expect(page.locator('[data-fixed-note]')).toHaveCount(0)
  expect(errors).toEqual([])
})

test('una tariffa propria sgancia il progetto dal cliente e togliendola torna a ereditare', async ({ page, request }) => {
  const client = 'CLSGANCIO'
  const name = `${client}_SITO`
  const owner = await post<{ id: number }>(request, '/api/clients', { name: client, hourlyRateCents: 4500 })
  await post(request, '/api/projects', { name, clientId: owner.id, billable: true })
  const errors = await start(page)

  await goTo(page, 'Anagrafica progetti')
  const row = page.locator(`[data-project="${name}"]`)
  await expect(row.locator('[data-rate]')).toHaveText('45,00 €/h (cliente)')

  await row.getByRole('button', { name, exact: true }).click()
  const rate = page.locator('#project-rate')
  await expect(rate).toHaveValue('')
  await expect(rate).toHaveAttribute('placeholder', 'eredita dal cliente: 45,00')
  await rate.fill('60')
  await page.getByRole('button', { name: 'Salva' }).click()
  await expect(row.locator('[data-rate]')).toHaveText('60,00 €/h')
  let saved = await readProject(request, name)
  expect(saved.hourlyRateCents).toBe(6000)
  expect(saved.effectiveHourlyRateCents).toBe(6000)

  await row.getByRole('button', { name, exact: true }).click()
  await expect(rate).toHaveValue('60')
  await rate.fill('')
  await page.getByRole('button', { name: 'Salva' }).click()
  await expect(row.locator('[data-rate]')).toHaveText('45,00 €/h (cliente)')
  saved = await readProject(request, name)
  expect(saved.hourlyRateCents).toBeNull()
  expect(saved.effectiveHourlyRateCents).toBe(4500)
  expect(errors).toEqual([])
})

test('un cliente segnato personale ha la casetta, e così i suoi progetti in «Anagrafica progetti» e nell\'esportazione', async ({ page, request }) => {
  const client = 'CLCASA'
  const name = `${client}_ORTO`
  const workName = 'CLLAVORO_SITO'
  const owner = await post<{ id: number }>(request, '/api/clients', { name: client })
  const work = await post<{ id: number }>(request, '/api/clients', { name: 'CLLAVORO' })
  const project = await post<{ id: number }>(request, '/api/projects', { name, clientId: owner.id, hourlyRateCents: 3000, billable: true })
  await post(request, '/api/projects', { name: workName, clientId: work.id, hourlyRateCents: 5000, billable: true })
  await post(request, '/api/entries', { description: 'semina', projectId: project.id, billable: true, start: '2025-12-02T09:00', end: '2025-12-02T10:00' })
  const errors = await start(page)

  await goTo(page, 'Clienti')
  const row = page.locator(`[data-client="${client}"]`)
  await expect(row.locator('[data-personal]')).toHaveCount(0)
  await row.getByRole('button', { name: client, exact: true }).click()
  await expect(page.getByRole('dialog')).toContainText('le voci nuove nascono non fatturabili')
  await page.locator('#client-personal').check()
  await page.getByRole('button', { name: 'Salva' }).click()
  await expect(row.locator('[data-personal]')).toBeVisible()
  await expect(page.locator('[data-client="CLLAVORO"] [data-personal]')).toHaveCount(0)
  const clients = await (await request.get('/api/clients?includeArchived=true')).json() as Array<{ name: string; personal: boolean }>
  expect(clients.find((saved) => saved.name === client)?.personal).toBe(true)

  await goTo(page, 'Anagrafica progetti')
  await expect(page.locator(`[data-project="${name}"] [data-personal]`)).toBeVisible()
  await expect(page.locator(`[data-project="${workName}"] [data-personal]`)).toHaveCount(0)

  await openClientExport(page, client, '2025-12-01', '2025-12-31')
  await expect(page.locator(`[data-project="${name}"] [data-personal]`)).toBeVisible()
  // L'id della tendina a scelta multipla sta su una casella nascosta: si apre con un clic sul suo contenitore.
  await page.locator('.p-multiselect:has(#billing-projects)').click()
  await expect(page.getByRole('option', { name, exact: true }).locator('[data-personal]')).toBeVisible()
  expect(errors).toEqual([])
})

test('un progetto a forfait si crea da «Anagrafica progetti» e nell\'anteprima resta senza importi e fuori dai totali', async ({ page, request }) => {
  const client = 'CLFORFAIT'
  const fixedName = `${client}_FISSO`
  const hourlyName = `${client}_ORE`
  const owner = await post<{ id: number }>(request, '/api/clients', { name: client })
  const hourly = await post<{ id: number }>(request, '/api/projects', { name: hourlyName, clientId: owner.id, hourlyRateCents: 5000, billable: true })
  await post(request, '/api/entries', { description: 'assistenza', projectId: hourly.id, billable: true, start: '2025-11-04T09:00', end: '2025-11-04T10:00' })
  const errors = await start(page)

  await goTo(page, 'Anagrafica progetti')
  await page.getByRole('button', { name: 'Nuovo progetto' }).click()
  const dialog = page.getByRole('dialog')
  await page.locator('#project-name').fill(fixedName)
  await page.locator('#project-client').click()
  await page.getByRole('option', { name: client, exact: true }).click()
  // Cambiare tipo di tariffa non perde ciò che si è scritto nell'altro.
  await page.locator('#project-rate').fill('70')
  await dialog.getByRole('button', { name: 'Forfait', exact: true }).click()
  await expect(page.locator('#project-rate')).toHaveCount(0)
  await page.locator('#project-fixed-amount').fill('2000')
  await page.locator('#project-fixed-quantity').fill('5')
  await page.locator('#project-fixed-description').fill('sito vetrina')
  await dialog.getByRole('button', { name: 'Tariffa oraria', exact: true }).click()
  await expect(page.locator('#project-rate')).toHaveValue('70')
  await dialog.getByRole('button', { name: 'Forfait', exact: true }).click()
  await expect(page.locator('#project-fixed-amount')).toHaveValue('2000')
  await page.getByRole('button', { name: 'Aggiungi' }).click()

  await expect(page.locator(`[data-project="${fixedName}"] [data-rate]`)).toHaveText('forfait: 5 giornate · 2.000,00 €')
  const saved = await readProject(request, fixedName)
  expect(saved.billingType).toBe('FIXED')
  expect(saved.fixedAmountCents).toBe(200000)
  expect(saved.fixedQuantity).toBe(5)
  expect(saved.fixedUnit).toBe('DAYS')
  expect(saved.fixedDescription).toBe('sito vetrina')
  await post(request, '/api/entries', { description: 'impaginazione', projectId: saved.id, billable: true, start: '2025-11-03T09:00', end: '2025-11-03T12:00' })

  await openClientExport(page, client, '2025-11-01', '2025-11-30')
  const fixed = page.locator(`[data-project="${fixedName}"]`)
  await expect(fixed.locator('[data-fixed-label]')).toContainText('5 giornate')
  await expect(fixed.locator('[data-fixed-label]')).toContainText('2.000,00 €')
  await expect(fixed.locator('[data-fixed-label]')).toContainText('sito vetrina')
  await expect(fixed.locator('[data-rate]')).toHaveText('forfait')
  await expect(fixed.locator('[data-amount]')).toHaveText('—')
  await expect(fixed).not.toContainText('la tariffa')
  await expect(fixed).toContainText('3:00')
  await expect(page.locator(`[data-project="${hourlyName}"] [data-rate]`)).toHaveText('50,00 €/h')
  await expect(page.locator(`[data-project="${hourlyName}"] [data-amount]`)).toHaveText('50,00 €')
  await expect(page.locator('[data-selected-amount]')).toHaveText('50,00 €')
  await expect(page.locator('[data-fixed-note]')).toHaveText('I forfait sono indicati come informazione e restano fuori dai totali.')

  await fixed.getByRole('button', { name: `Descrizioni di ${fixedName}` }).click()
  const line = page.locator('tr.billing-line', { hasText: 'impaginazione' })
  await expect(line).toContainText('3:00')
  await expect(line.locator('td').last()).toHaveText('—')

  await fixed.getByRole('checkbox').uncheck()
  await expect(page.locator('[data-fixed-note]')).toHaveCount(0)
  await expect(page.locator('[data-selected-amount]')).toHaveText('50,00 €')
  expect(errors).toEqual([])
})
