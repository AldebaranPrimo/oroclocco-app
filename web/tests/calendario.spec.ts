// Prove del calendario con il mouse reale: crea, sposta, ridimensiona, modifica, duplica e cancella, verifica il blocco
// delle voci fatturate, l'aspetto delle voci fatturabili e no, la scheda al passaggio del mouse, il titolo della
// settimana e la casetta dei progetti personali, le cui voci nuove nascono non fatturabili, e la nota interna, che non
// arriva all'esportazione, le ore di ogni voce, i due totali (fatturabili a ore e tutte), gli orari a quarti d'ora e le
// festività nazionali, con il nome sul giorno, e la scelta «Lavorazioni personali», che nasconde le voci dei clienti
// personali.
// I dati si preparano dall'MCP
// e dall'API, e gli esiti si controllano leggendo l'API.
import { expect, test, type APIRequestContext, type Locator, type Page } from '@playwright/test'

// Ogni prova usa una settimana fissa e sua: il database è condiviso per tutta l'esecuzione.
const monday = (n: number) => new Date(Date.UTC(2026, 0, 5 + n * 7)).toISOString().slice(0, 10)

interface Entry { id: number; start: string; end: string; description: string; invoicedOn: string | null; billable: boolean; clientPersonal: boolean }

async function mcp(request: APIRequestContext, name: string, args: Record<string, unknown>) {
  const response = await request.post('/mcp', {
    headers: { Accept: 'application/json, text/event-stream', 'Content-Type': 'application/json' },
    data: { jsonrpc: '2.0', id: 1, method: 'tools/call', params: { name, arguments: args } },
  })
  expect(response.ok()).toBeTruthy()
  const text = await response.text()
  const payload = JSON.parse(text.split('\n').find((line) => line.startsWith('data: '))?.slice(6) ?? text)
  return JSON.parse(payload.result.content[0].text)
}

const addEntry = async (request: APIRequestContext, data: object): Promise<Entry> =>
  (await request.post('/api/entries', { data })).json()

const readEntries = async (request: APIRequestContext, day: string): Promise<Entry[]> =>
  (await request.get(`/api/entries?from=${day}&to=${day}`)).json()

/** Apre il calendario sulla data indicata, di norma nella vista settimana; preferences aggiunge altre preferenze salvate. */
async function open(page: Page, day: string, preferences: object = {}): Promise<string[]> {
  const errors: string[] = []
  page.on('pageerror', (error) => errors.push(error.message))
  page.on('console', (message) => { if (message.type() === 'error') errors.push(message.text()) })
  // Queste prove calcolano le posizioni del mouse sulle 24 ore intere.
  await page.addInitScript((saved) => localStorage.setItem('oroclocco.preferenze', JSON.stringify(saved)), { workingHours: false, ...preferences })
  await page.goto(`/?date=${day}`)
  await page.locator('[data-date]').first().waitFor()
  return errors
}

const column = (page: Page, day: string) => page.locator(`[data-date="${day}"]`).last()

/** Porta in vista il minuto indicato e restituisce la sua posizione a schermo nella colonna. */
async function point(target: Locator, minutes: number): Promise<{ x: number; y: number }> {
  await target.evaluate((element, fraction) => {
    const box = element.getBoundingClientRect()
    window.scrollTo(0, box.top + window.scrollY + box.height * fraction - 450)
  }, minutes / 1440)
  const box = (await target.boundingBox())!
  return { x: box.x + box.width / 2, y: box.y + (minutes / 1440) * box.height + 1 }
}

async function drag(page: Page, from: { x: number; y: number }, to: { x: number; y: number }): Promise<void> {
  await page.mouse.move(from.x, from.y)
  await page.waitForTimeout(80)
  await page.mouse.down()
  await page.mouse.move(from.x + 1, from.y + 6, { steps: 3 })
  await page.mouse.move(to.x, to.y, { steps: 12 })
  await page.waitForTimeout(80)
  await page.mouse.up()
  await page.waitForTimeout(250)
}

/** Cliente con denominazione completa e progetto fatturabile a 50 €/h, con persona di riferimento; restituisce l'id del progetto. */
async function addBillableProject(request: APIRequestContext, client: string, project: string): Promise<number> {
  const owner = await (await request.post('/api/clients', { data: { name: client, fullName: `${client} Sviluppo srl` } })).json()
  const created = await (await request.post('/api/projects', {
    data: { name: project, fullName: 'Negozio Aurora', contactPerson: 'Anna', clientId: owner.id, hourlyRateCents: 5000, billable: true, color: '#03a9f4' },
  })).json()
  return created.id
}

const entryBox = (page: Page, id: number) => page.locator(`[data-entry="${id}"]`).boundingBox() as Promise<{ x: number; y: number; width: number; height: number }>

test('il calendario si apre senza password e un sito estraneo viene respinto', async ({ page, request }) => {
  await page.goto('/')
  await expect(page.locator('[data-date]').first()).toBeVisible()
  await expect(page.locator('input[type="password"]')).toHaveCount(0)
  const foreign = await request.get('/api/tags', { headers: { Origin: 'https://sito-estraneo.example' } })
  expect(foreign.status()).toBe(403)
})

test('mostra le voci con il totale del giorno e del periodo', async ({ page, request }) => {
  const day = monday(0)
  const entry = await addEntry(request, { description: 'analisi', start: `${day}T09:00`, end: `${day}T10:30` })
  await addEntry(request, { description: 'riunione', start: `${day}T11:00`, end: `${day}T11:30` })
  await open(page, day)
  await expect(page.locator(`[data-entry="${entry.id}"]`)).toContainText('analisi')
  await expect(page.locator(`[data-day-total="${day}"]`)).toHaveText('2:00')
  await expect(page.locator('[data-total]')).toHaveText('2:00')
})

test('un clic su uno spazio vuoto apre la finestra e aggiunge la voce', async ({ page, request }) => {
  const day = monday(1)
  const errors = await open(page, day)
  const at = await point(column(page, day), 14 * 60)
  await page.mouse.click(at.x, at.y)
  await expect(page.getByRole('dialog')).toContainText('Nuova voce')
  await expect(page.locator('#entry-start')).toHaveValue('14:00')
  await expect(page.locator('#entry-end')).toHaveValue('15:00')
  await page.locator('#entry-description').fill('dal calendario')
  await page.getByRole('button', { name: 'Aggiungi' }).click()
  await expect(page.locator('.entry', { hasText: 'dal calendario' })).toBeVisible()
  const [saved] = await readEntries(request, day)
  expect(saved.start).toBe(`${day}T14:00:00+01:00`)
  expect(saved.end).toBe(`${day}T15:00:00+01:00`)
  expect(errors).toEqual([])
})

test('un trascinamento su uno spazio vuoto propone la durata selezionata', async ({ page }) => {
  const day = monday(2)
  const errors = await open(page, day)
  const target = column(page, day)
  const from = await point(target, 9 * 60)
  const box = (await target.boundingBox())!
  // La selezione comprende la fascia di 15 minuti in cui si rilascia il mouse: qui l'ultima è 11:15-11:30.
  await drag(page, from, { x: from.x, y: box.y + ((11 * 60 + 29) / 1440) * box.height })
  await expect(page.locator('#entry-start')).toHaveValue('09:00')
  await expect(page.locator('#entry-end')).toHaveValue('11:30')
  expect(errors).toEqual([])
})

test('spostare e ridimensionare salva i nuovi orari', async ({ page, request }) => {
  const day = monday(3)
  const entry = await addEntry(request, { description: 'da spostare', start: `${day}T09:00`, end: `${day}T10:00` })
  await open(page, day)
  const target = column(page, day)
  await point(target, 9 * 60)
  const height = (await target.boundingBox())!.height

  let box = await entryBox(page, entry.id)
  await drag(page, { x: box.x + box.width / 2, y: box.y + box.height / 2 }, { x: box.x + box.width / 2, y: box.y + box.height / 2 + (height / 1440) * 120 })
  await expect.poll(async () => (await readEntries(request, day))[0].start).toBe(`${day}T11:00:00+01:00`)

  box = await entryBox(page, entry.id)
  await page.locator(`[data-entry="${entry.id}"]`).hover()
  await drag(page, { x: box.x + box.width / 2, y: box.y + box.height - 2 }, { x: box.x + box.width / 2, y: box.y + box.height - 2 + (height / 1440) * 60 })
  await expect.poll(async () => (await readEntries(request, day))[0].end).toBe(`${day}T13:00:00+01:00`)
})

test('si modifica e si cancella una voce dalla finestra', async ({ page, request }) => {
  const day = monday(4)
  const entry = await addEntry(request, { description: 'prima', start: `${day}T09:00`, end: `${day}T10:00` })
  await open(page, day)
  await page.locator(`[data-entry="${entry.id}"]`).click()
  await page.locator('#entry-description').fill('dopo')
  await page.getByRole('button', { name: 'Salva' }).click()
  await expect(page.locator(`[data-entry="${entry.id}"]`)).toContainText('dopo')

  await page.locator(`[data-entry="${entry.id}"]`).click()
  await page.getByRole('button', { name: 'Elimina' }).click()
  await expect(page.getByRole('dialog')).toContainText('Premi di nuovo')
  await page.getByRole('button', { name: 'Conferma: elimina' }).click()
  await expect(page.locator(`[data-entry="${entry.id}"]`)).toHaveCount(0)
  expect(await readEntries(request, day)).toEqual([])
})

test('di norma si vedono le ore lavorative, salvo le voci che ne escono, e il menu le mostra tutte', async ({ page, request }) => {
  const day = monday(7)
  await page.goto(`/?date=${day}`)
  await page.locator('[data-date]').first().waitFor()
  await expect(page.locator('[data-time="07:00:00"]').first()).toBeAttached()
  await expect(page.locator('[data-time="06:00:00"]')).toHaveCount(0)
  await expect(page.locator('[data-time="19:00:00"]')).toHaveCount(0)

  await addEntry(request, { description: 'di notte', start: `${day}T05:30`, end: `${day}T06:00` })
  await page.reload()
  await expect(page.locator('.entry', { hasText: 'di notte' })).toBeVisible()
  await expect(page.locator('[data-time="05:00:00"]').first()).toBeAttached()
  await expect(page.locator('[data-time="04:00:00"]')).toHaveCount(0)

  await page.getByRole('menuitem', { name: 'Solo ore lavorative' }).click()
  await expect(page.locator('[data-time="00:00:00"]').first()).toBeAttached()
  await expect(page.locator('[data-time="23:00:00"]').first()).toBeAttached()
})

test('il mese mostra i totali del solo mese, sposta una voce di giorno e un clic porta alla settimana', async ({ page, request }) => {
  // Giugno 2026 non è usato dalle altre prove; il 1° luglio cadrebbe nell'ultima riga della griglia di giugno.
  const entry = await addEntry(request, { description: 'nel mese', start: '2026-06-10T09:00', end: '2026-06-10T10:30' })
  await addEntry(request, { description: 'mese dopo', start: '2026-07-01T09:00', end: '2026-07-01T10:00' })
  const errors = await open(page, '2026-06-10', { view: 'dayGridMonth' })

  await expect(page.locator(`[data-entry="${entry.id}"]`)).toBeVisible()
  await expect(page.locator('[data-day-total="2026-06-10"]')).toHaveText('1:30')
  await expect(page.locator('[data-total]')).toHaveText('1:30')

  const box = await entryBox(page, entry.id)
  const target = (await column(page, '2026-06-11').boundingBox())!
  await drag(page, { x: box.x + box.width / 2, y: box.y + box.height / 2 }, { x: target.x + target.width / 2, y: target.y + target.height / 2 })
  await expect.poll(async () => (await readEntries(request, '2026-06-11'))[0]?.start).toBe('2026-06-11T09:00:00+02:00')
  expect((await readEntries(request, '2026-06-11'))[0].end).toBe('2026-06-11T10:30:00+02:00')

  const empty = (await column(page, '2026-06-17').boundingBox())!
  await page.mouse.click(empty.x + empty.width / 2, empty.y + empty.height - 4)
  await expect(page.locator('[data-time="09:00:00"]').first()).toBeAttached()
  await expect(page.getByRole('dialog')).toHaveCount(0)
  await expect(page.locator('[data-day-total="2026-06-17"]')).toHaveText('0:00')
  expect(errors).toEqual([])
})

test('dalle pagine dedicate si gestiscono clienti e progetti', async ({ page, request }) => {
  const errors = await open(page, monday(6))
  await page.getByRole('menuitem', { name: 'Clienti', exact: true }).click()
  await expect(page.getByRole('heading', { name: 'Clienti', exact: true })).toBeVisible()

  await page.getByRole('button', { name: 'Nuovo cliente' }).click()
  await page.locator('#client-name').fill('ACME')
  await page.getByRole('button', { name: 'Aggiungi' }).click()
  await expect(page.locator('[data-client="ACME"]')).toBeVisible()

  await page.getByRole('menuitem', { name: 'Anagrafica progetti', exact: true }).click()
  await expect(page.getByRole('heading', { name: 'Anagrafica progetti', exact: true })).toBeVisible()
  await page.getByRole('button', { name: 'Nuovo progetto' }).click()
  await page.locator('#project-name').fill('ACME_SITO')
  await page.locator('#project-full-name').fill('Nuovo sito istituzionale')
  await page.locator('#project-contact').fill('Anna Verdi')
  await page.locator('#project-rate').fill('62,50')
  await page.locator('#project-client').click()
  await page.getByRole('option', { name: 'ACME', exact: true }).click()
  await page.getByRole('button', { name: 'Aggiungi' }).click()

  const row = page.locator('[data-project="ACME_SITO"]')
  await expect(row).toContainText('Nuovo sito istituzionale')
  await expect(row).toContainText('Anna Verdi')
  await expect(row).toContainText('62,50')

  await row.getByRole('button', { name: 'ACME_SITO' }).click()
  await page.locator('#project-contact').fill('Luca Rossi')
  await page.getByRole('button', { name: 'Salva' }).click()
  await expect(row).toContainText('Luca Rossi')

  await row.getByRole('button', { name: 'Archivia' }).click()
  await expect(row).toHaveCount(0)
  const projects = await (await request.get('/api/projects?includeArchived=true')).json() as Array<{ name: string; archived: boolean; hourlyRateCents: number }>
  const saved = projects.find((project) => project.name === 'ACME_SITO')!
  expect(saved.archived).toBe(true)
  expect(saved.hourlyRateCents).toBe(6250)
  expect(errors).toEqual([])
})

test('una voce fatturata resta ferma, si legge soltanto e si sblocca con un comando esplicito', async ({ page, request }) => {
  const day = monday(5)
  const project = await mcp(request, 'add_project', { name: 'ORO_FATTURATO' })
  const entry = await addEntry(request, { description: 'bloccata', projectId: project.id, start: `${day}T09:00`, end: `${day}T10:00` })
  await mcp(request, 'mark_invoiced', { projectId: project.id, from: day, to: day, invoicedOn: '2026-02-01', invoiceReference: '12/2026', confirm: true })

  await open(page, day)
  const block = page.locator(`[data-entry="${entry.id}"]`)
  await expect(block).toHaveClass(/entry-invoiced/)

  const target = column(page, day)
  await point(target, 9 * 60)
  const box = await entryBox(page, entry.id)
  const height = (await target.boundingBox())!.height
  await drag(page, { x: box.x + box.width / 2, y: box.y + box.height / 2 }, { x: box.x + box.width / 2, y: box.y + box.height / 2 + (height / 1440) * 120 })
  await page.keyboard.press('Escape')
  expect((await readEntries(request, day))[0].start).toBe(`${day}T09:00:00+01:00`)

  await block.click()
  const dialog = page.getByRole('dialog', { name: 'Voce di tempo' })
  await expect(dialog).toContainText('Fatturata il 01/02/2026, fattura 12/2026. Per modificarla annulla prima la fatturazione.')
  await expect(page.locator('#entry-description')).toBeDisabled()
  await expect(page.getByRole('button', { name: 'Salva' })).toHaveCount(0)

  // La finestra di conferma si chiude con «Lascia com'è» o con Esc, senza cambiare nulla e senza chiudere la voce.
  const clear = dialog.getByRole('button', { name: 'Annulla fatturazione', exact: true })
  const confirmDialog = page.getByRole('dialog', { name: 'Annullare la fatturazione?' })
  await clear.click()
  await expect(confirmDialog).toContainText(
    'Questa voce, fatturata il 01/02/2026, fattura 12/2026, torna da fatturare e si può di nuovo modificare. Data e riferimento della fattura vengono cancellati.',
  )
  await confirmDialog.getByRole('button', { name: 'Lascia com\'è', exact: true }).click()
  await expect(confirmDialog).toHaveCount(0)
  await expect(dialog).toBeVisible()
  await clear.click()
  await expect(confirmDialog).toBeVisible()
  await page.keyboard.press('Escape')
  await expect(confirmDialog).toHaveCount(0)
  await expect(dialog).toBeVisible()
  expect((await readEntries(request, day))[0].invoicedOn).toBe('2026-02-01')

  await clear.click()
  await confirmDialog.getByRole('button', { name: 'Annulla fatturazione', exact: true }).click()
  await expect(dialog).toHaveCount(0)
  await expect(block).not.toHaveClass(/entry-invoiced/)
  expect((await readEntries(request, day))[0].invoicedOn).toBeNull()
})

test('una voce fatturabile ha il segno €, una non fatturabile il contorno tratteggiato, e il titolo porta sigla e cliente', async ({ page, request }) => {
  const day = monday(9)
  const projectId = await addBillableProject(request, 'SEGNO', 'SEGNO_SITO')
  const billable = await addEntry(request, { description: 'da fatturare', projectId, billable: true, start: `${day}T09:00`, end: `${day}T10:00` })
  const internal = await addEntry(request, { description: 'interna', projectId, billable: false, start: `${day}T11:00`, end: `${day}T11:30` })
  const errors = await open(page, day)

  const paid = page.locator(`[data-entry="${billable.id}"]`)
  await expect(paid).toHaveClass(/entry-billable/)
  await expect(paid.locator('.billable-mark')).toHaveText('€')
  await expect(paid.locator('.entry-project')).toContainText('SEGNO_SITO · SEGNO')

  const free = page.locator(`[data-entry="${internal.id}"]`)
  await expect(free).toHaveClass(/entry-unbillable/)
  await expect(free.locator('.billable-mark')).toHaveCount(0)
  expect(await free.evaluate((element) => getComputedStyle(element).borderTopStyle)).toBe('dashed')
  expect(errors).toEqual([])
})

test('una voce fatturabile di un progetto a forfait ha l\'icona del pacchetto al posto di €, e una non fatturabile resta tratteggiata', async ({ page, request }) => {
  const day = monday(21)
  const owner = await (await request.post('/api/clients', { data: { name: 'FISSO' } })).json()
  const project = await (await request.post('/api/projects', {
    data: { name: 'FISSO_FASE', clientId: owner.id, billable: true, billingType: 'FIXED', fixedAmountCents: 330000, fixedQuantity: 8, fixedUnit: 'DAYS' },
  })).json()
  const logged = await addEntry(request, { description: 'ore a forfait', projectId: project.id, billable: true, start: `${day}T09:00`, end: `${day}T10:00` })
  const internal = await addEntry(request, { description: 'interna', projectId: project.id, billable: false, start: `${day}T11:00`, end: `${day}T11:30` })
  const errors = await open(page, day)

  const fixed = page.locator(`[data-entry="${logged.id}"]`)
  await expect(fixed).toHaveClass(/entry-billable/)
  await expect(fixed.locator('.billable-mark')).toHaveClass(/fixed-mark/)
  await expect(fixed.locator('.billable-mark svg')).toHaveCount(1)
  await expect(fixed.locator('.billable-mark')).not.toContainText('€')
  await expect(fixed).toHaveAttribute('aria-label', /a forfait/)

  const free = page.locator(`[data-entry="${internal.id}"]`)
  await expect(free).toHaveClass(/entry-unbillable/)
  await expect(free.locator('.billable-mark')).toHaveCount(0)

  // Nella finestra della voce, accanto a «Fatturabile», l'indicazione del forfait con i suoi dati.
  await fixed.click()
  await expect(page.locator('[data-dialog-fixed]')).toContainText('forfait: 8 giornate · 3.300,00 €')
  await page.getByRole('button', { name: 'Annulla' }).click()
  const hourly = await addBillableProject(request, 'FISSO_ORE', 'FISSO_ORE_SITO')
  const plain = await addEntry(request, { description: 'a ore', projectId: hourly, billable: true, start: `${day}T14:00`, end: `${day}T15:00` })
  await page.locator(`[data-entry="${plain.id}"]`).click()
  await expect(page.getByRole('dialog')).toContainText('Voce di tempo')
  await expect(page.locator('[data-dialog-fixed]')).toHaveCount(0)
  expect(errors).toEqual([])
})

test('al passaggio del mouse una scheda mostra progetto, orario e importo, e sparisce quando il mouse esce', async ({ page, request }) => {
  const day = monday(9)
  const projectId = await addBillableProject(request, 'SCHEDA', 'SCHEDA_SITO')
  const entry = await addEntry(request, { description: 'call di verifica', projectId, billable: true, start: `${day}T14:00`, end: `${day}T15:30` })
  const errors = await open(page, day)

  const block = page.locator(`[data-entry="${entry.id}"]`)
  await block.hover()
  const card = page.locator('[data-entry-card]')
  await expect(card).toBeVisible()
  await expect(card).toContainText('Negozio Aurora · SCHEDA_SITO · cliente SCHEDA Sviluppo srl')
  await expect(card.locator('[data-card-hours]')).toHaveText('1:30')
  await expect(card).toContainText('lunedì 9 marzo, 14:00–15:30')
  await expect(card).toContainText('sì · 50,00 €/h · 75,00 €')
  await expect(card).toContainText('da fatturare')
  await expect(card).toContainText('Anna')
  await expect(card).toContainText('call di verifica')

  await page.mouse.move(5, 5)
  await expect(card).toHaveCount(0)
  expect(errors).toEqual([])
})

test('le ore stanno sul blocco, nella scheda e nella finestra; i totali separano le fatturabili a ore dal resto', async ({ page, request }) => {
  const day = monday(26)
  const hourly = await addBillableProject(request, 'ORE', 'ORE_SITO')
  const owner = await (await request.post('/api/clients', { data: { name: 'ORE_FORFAIT' } })).json()
  const fixed = await (await request.post('/api/projects', {
    data: { name: 'ORE_PACCHETTO', clientId: owner.id, billable: true, billingType: 'FIXED', fixedAmountCents: 100000, fixedQuantity: 2, fixedUnit: 'DAYS' },
  })).json()
  const entry = await addEntry(request, { description: 'sviluppo', projectId: hourly, billable: true, start: `${day}T09:00`, end: `${day}T11:30` })
  await addEntry(request, { description: 'pacchetto', projectId: fixed.id, billable: true, start: `${day}T12:00`, end: `${day}T13:00` })
  await addEntry(request, { description: 'formazione', billable: false, start: `${day}T14:00`, end: `${day}T14:30` })
  const errors = await open(page, day)

  // Fatturabili a ore: solo la voce a ore; il forfait e la non fatturabile contano solo nel totale.
  await expect(page.locator(`[data-day-billable="${day}"]`)).toHaveText('2:30')
  await expect(page.locator(`[data-day-total="${day}"]`)).toHaveText('4:00')
  await expect(page.locator('[data-billable-total]')).toHaveText('2:30')
  await expect(page.locator('[data-total]')).toHaveText('4:00')

  const block = page.locator(`[data-entry="${entry.id}"]`)
  await expect(block.locator('[data-entry-hours]')).toHaveText('2:30')
  await block.hover()
  await expect(page.locator('[data-card-hours]')).toHaveText('2:30')
  await page.mouse.move(5, 5)

  // Inizio e fine solo a quarti d'ora, e le ore si ricalcolano cambiando la fine.
  await block.click()
  await expect(page.locator('[data-dialog-hours]')).toHaveText('2:30')
  const minutes = await page.locator('#entry-start option').evaluateAll((options) => [...new Set(options.map((option) => (option as HTMLOptionElement).value.slice(3)))])
  expect(minutes).toEqual(['00', '15', '30', '45'])
  await page.locator('#entry-end').selectOption('12:15')
  await expect(page.locator('[data-dialog-hours]')).toHaveText('3:15')
  await page.getByRole('button', { name: 'Salva' }).click()
  await expect(page.locator(`[data-day-billable="${day}"]`)).toHaveText('3:15')
  expect(errors).toEqual([])
})

test('durante lo spostamento e l\'allungamento un riquadro mostra la fascia nuova, le ore e quella di prima', async ({ page, request }) => {
  const day = monday(28)
  const entry = await addEntry(request, { description: 'da spostare', start: `${day}T09:00`, end: `${day}T10:00` })
  const errors = await open(page, day)
  const lane = column(page, day)

  // Spostamento di mezz'ora in giù, a mouse ancora premuto.
  const from = await point(lane, 9 * 60 + 30)
  const box = (await lane.boundingBox())!
  const step = box.height / 1440
  await page.mouse.move(from.x, from.y)
  await page.mouse.down()
  await page.mouse.move(from.x, from.y + 6, { steps: 3 })
  await page.mouse.move(from.x, from.y + 30 * step, { steps: 10 })
  const tip = page.locator('[data-drag-tip]')
  await expect(tip).toContainText('09:30–10:30')
  await expect(tip).toContainText('1:00')
  await expect(tip).toContainText('era 09:00–10:00')
  await page.mouse.up()
  await expect(tip).toHaveCount(0)
  await expect.poll(async () => (await readEntries(request, day))[0]?.start.slice(11, 16)).toBe('09:30')

  // Allungamento dal bordo basso di un quarto d'ora.
  const moved = await entryBox(page, entry.id)
  const edge = { x: moved.x + moved.width / 2, y: moved.y + moved.height - 2 }
  await page.mouse.move(edge.x, edge.y)
  await page.mouse.down()
  await page.mouse.move(edge.x, edge.y + 6, { steps: 3 })
  await page.mouse.move(edge.x, edge.y + 15 * step, { steps: 8 })
  await expect(tip).toContainText('09:30–10:45')
  await expect(tip).toContainText('1:15')
  await page.mouse.up()
  await expect.poll(async () => (await readEntries(request, day))[0]?.end.slice(11, 16)).toBe('10:45')
  expect(errors).toEqual([])
})

test('l\'orario di lavoro si imposta dalla pagina e dall\'MCP: dicitura del menu e ore non lavorative scure', async ({ page, request }) => {
  // Il database è condiviso: alla fine l'orario torna quello di partenza, che le altre prove si aspettano.
  try {
    await mcp(request, 'update_work_schedule', { start: '08:00', end: '18:00', breakStart: '13:00', breakEnd: '14:00', days: [1, 2, 3, 4, 5] })
    expect(await mcp(request, 'get_work_schedule', {})).toMatchObject({ start: '08:00', end: '18:00', breakStart: '13:00', breakEnd: '14:00' })
    const errors = await open(page, monday(29), { workingDays: false })

    await expect(page.getByRole('menuitem', { name: /Solo ore lavorative \(8-18\)/ })).toBeVisible()
    // Fuori orario, pausa, sabato e domenica sono scuri.
    expect(await page.locator('.non-working').count()).toBeGreaterThan(0)

    await page.getByRole('menuitem', { name: 'Impostazioni', exact: true }).click()
    await expect(page.locator('#work-start')).toHaveValue('08:00')
    await expect(page.locator('#break-start')).toHaveValue('13:00')
    await page.locator('#work-end').selectOption('17:30')
    await page.locator('[data-day="6"]').check()
    await expect(page.locator('[data-unsaved]')).toBeVisible()
    await page.getByRole('button', { name: 'Salva' }).click()
    await expect(page.locator('[data-unsaved]')).toHaveCount(0)
    expect(await (await request.get('/api/work-schedule')).json()).toMatchObject({ end: '17:30', days: [1, 2, 3, 4, 5, 6] })

    // Un orario incoerente si rifiuta con il motivo.
    await page.locator('#break-end').selectOption('18:00')
    await page.getByRole('button', { name: 'Salva' }).click()
    await expect(page.getByText('La pausa deve stare dentro la giornata')).toBeVisible()

    await page.getByRole('menuitem', { name: 'Calendario', exact: true }).click()
    await expect(page.getByRole('menuitem', { name: /Solo ore lavorative \(8-17:30\)/ })).toBeVisible()
    expect(errors.filter((error) => !error.includes('400'))).toEqual([])
  } finally {
    await mcp(request, 'update_work_schedule', { start: '07:00', end: '19:00', removeBreak: true, days: [1, 2, 3, 4, 5] })
  }
})

test('un orario salvato fuori dai quarti d\'ora resta fra le scelte della finestra', async ({ page, request }) => {
  const day = monday(27)
  const entry = await addEntry(request, { description: 'importata', start: `${day}T09:07`, end: `${day}T10:00` })
  const errors = await open(page, day)
  await page.locator(`[data-entry="${entry.id}"]`).click()
  await expect(page.locator('#entry-start')).toHaveValue('09:07')
  await expect(page.locator('[data-dialog-hours]')).toHaveText('0:53')
  await page.locator('#entry-description').fill('importata e corretta')
  await page.getByRole('button', { name: 'Salva' }).click()
  await expect(page.getByRole('dialog')).toHaveCount(0)
  expect((await readEntries(request, day))[0].start).toBe(entry.start)
  expect(errors).toEqual([])
})

test('la nota interna si scrive dalla finestra, compare nella scheda e dall\'MCP, ma non nell\'anteprima dell\'esportazione', async ({ page, request }) => {
  const day = monday(13)
  const projectId = await addBillableProject(request, 'NOTA', 'NOTA_SITO')
  const entry = await addEntry(request, { description: 'analisi del modulo contatti', projectId, billable: true, start: `${day}T09:00`, end: `${day}T10:00` })
  const errors = await open(page, day)

  await page.locator(`[data-entry="${entry.id}"]`).click()
  await expect(page.locator('#entry-internal-note')).toHaveValue('')
  await page.locator('#entry-internal-note').fill('chiesto da Anna al telefono')
  await page.getByRole('button', { name: 'Salva' }).click()
  await expect(page.getByRole('dialog')).toHaveCount(0)

  await page.locator(`[data-entry="${entry.id}"]`).hover()
  await expect(page.locator('[data-entry-card] [data-entry-note]')).toHaveText('Nota internachiesto da Anna al telefono')

  const listed = await mcp(request, 'list_entries', { from: day, to: day })
  expect(listed.entries.map((saved: { internalNote: string }) => saved.internalNote)).toEqual(['chiesto da Anna al telefono'])

  const preview = await request.post('/api/export/preview', { data: { projectIds: [projectId], from: day, to: day, includeTags: true } })
  expect(preview.ok()).toBeTruthy()
  const text = await preview.text()
  expect(text).toContain('analisi del modulo contatti')
  expect(text).not.toContain('Anna al telefono')
  expect(errors).toEqual([])
})

test('«Duplica» copia una voce su un altro giorno senza toccare l\'originale', async ({ page, request }) => {
  const day = monday(10)
  const next = new Date(Date.parse(`${day}T00:00:00Z`) + 86_400_000).toISOString().slice(0, 10)
  const entry = await addEntry(request, { description: 'da copiare', billable: true, start: `${day}T09:00`, end: `${day}T10:30` })
  const errors = await open(page, day)

  await page.locator(`[data-entry="${entry.id}"]`).click()
  await page.getByRole('button', { name: 'Duplica' }).click()
  await expect(page.getByRole('dialog')).toContainText('Nuova voce')
  await expect(page.locator('#entry-description')).toHaveValue('da copiare')
  await page.locator('#entry-date').fill(next)
  await page.getByRole('button', { name: 'Aggiungi' }).click()
  await expect(page.getByRole('dialog')).toHaveCount(0)
  await expect(page.locator('.entry', { hasText: 'da copiare' })).toHaveCount(2)

  const [copy] = await readEntries(request, next)
  expect(copy.description).toBe('da copiare')
  expect(copy.start).toBe(`${next}T09:00:00+01:00`)
  expect(copy.end).toBe(`${next}T10:30:00+01:00`)
  expect((await readEntries(request, day)).map((saved) => saved.id)).toEqual([entry.id])
  expect(errors).toEqual([])
})

test('le voci di un progetto personale hanno la casetta e quelle nuove nascono non fatturabili', async ({ page, request }) => {
  const day = monday(8)
  const workId = await addBillableProject(request, 'LAVORO', 'LAVORO_SITO')
  const home = await (await request.post('/api/clients', { data: { name: 'CASA', personal: true } })).json()
  const personal = await (await request.post('/api/projects', { data: { name: 'CASA_ORTO', clientId: home.id, billable: true, color: '#4caf50' } })).json()
  const existing = await addEntry(request, { description: 'orto vecchio', projectId: personal.id, billable: true, start: `${day}T09:00`, end: `${day}T10:00` })
  const other = await addEntry(request, { description: 'lavoro vero', projectId: workId, billable: true, start: `${day}T11:00`, end: `${day}T12:00` })
  const errors = await open(page, day)

  const block = page.locator(`[data-entry="${existing.id}"]`)
  await expect(block.locator('.entry-project [data-personal]')).toBeVisible()
  await expect(block.locator('.billable-mark')).toHaveText('€')
  // La casetta non spinge l'orario fuori dal blocco.
  const blockBox = (await block.boundingBox())!
  const timeBox = (await block.locator('.entry-time').boundingBox())!
  expect(timeBox.x + timeBox.width).toBeLessThanOrEqual(blockBox.x + blockBox.width + 1)
  await expect(page.locator(`[data-entry="${other.id}"] [data-personal]`)).toHaveCount(0)
  await block.hover()
  await expect(page.locator('[data-entry-card] [data-personal]')).toBeVisible()
  await page.mouse.move(5, 5)

  // Il progetto di lavoro accende «Fatturabile», quello personale lo spegne, anche se il progetto è fatturabile.
  const at = await point(column(page, day), 14 * 60)
  await page.mouse.click(at.x, at.y)
  await expect(page.getByRole('dialog')).toContainText('Nuova voce')
  await page.locator('#entry-description').fill('orto nuovo')
  await page.locator('#entry-project').click()
  await expect(page.getByRole('option', { name: 'LAVORO_SITO — Negozio Aurora', exact: true }).locator('[data-personal]')).toHaveCount(0)
  await page.getByRole('option', { name: 'LAVORO_SITO — Negozio Aurora', exact: true }).click()
  await expect(page.locator('#entry-billable')).toBeChecked()
  await page.locator('#entry-project').click()
  const option = page.getByRole('option', { name: 'CASA_ORTO', exact: true })
  await expect(option.locator('[data-personal]')).toBeVisible()
  await option.click()
  await expect(page.locator('#entry-billable')).not.toBeChecked()
  await page.getByRole('button', { name: 'Aggiungi' }).click()
  await expect(page.getByRole('dialog')).toHaveCount(0)

  const added = page.locator('.entry', { hasText: 'orto nuovo' })
  await expect(added).toHaveClass(/entry-unbillable/)
  await expect(added.locator('.billable-mark')).toHaveCount(0)
  await expect(added.locator('[data-personal]')).toBeVisible()
  const saved = (await readEntries(request, day)).find((entry) => entry.description === 'orto nuovo')!
  expect(saved.billable).toBe(false)
  expect(saved.clientPersonal).toBe(true)
  expect(errors).toEqual([])
})

/** Cliente personale con un progetto; restituisce l'id del progetto. */
async function addPersonalProject(request: APIRequestContext, client: string, project: string): Promise<number> {
  const owner = await (await request.post('/api/clients', { data: { name: client, personal: true } })).json()
  return (await (await request.post('/api/projects', { data: { name: project, clientId: owner.id } })).json()).id
}

const personalItem = (page: Page) => page.getByRole('menuitem', { name: 'Lavorazioni personali' })

test('«Lavorazioni personali» nasconde le sole voci personali, anche da totali e fascia oraria, e la scelta si ricorda', async ({ page, request }) => {
  // Ottobre 2026 non è usato dalle altre prove: servono anche i totali del mese.
  const day = '2026-10-13'
  const hourly = await addBillableProject(request, 'PERS_LAV', 'PERS_LAV_SITO')
  const owner = await (await request.post('/api/clients', { data: { name: 'PERS_FISSO' } })).json()
  const fixed = await (await request.post('/api/projects', {
    data: { name: 'PERS_FISSO_FASE', clientId: owner.id, billable: true, billingType: 'FIXED', fixedAmountCents: 100000, fixedQuantity: 2, fixedUnit: 'DAYS' },
  })).json()
  const personal = await addPersonalProject(request, 'PERS_CASA', 'PERS_CASA_ORTO')
  const work = await addEntry(request, { description: 'a ore', projectId: hourly, billable: true, start: `${day}T09:00`, end: `${day}T11:00` })
  const others = [
    await addEntry(request, { description: 'a forfait', projectId: fixed.id, billable: true, start: `${day}T11:00`, end: `${day}T12:00` }),
    await addEntry(request, { description: 'non fatturabile', projectId: hourly, billable: false, start: `${day}T14:00`, end: `${day}T14:30` }),
    await addEntry(request, { description: 'senza progetto', billable: false, start: `${day}T15:00`, end: `${day}T15:30` }),
  ]
  const hidden = [
    await addEntry(request, { description: 'orto', projectId: personal, billable: false, start: `${day}T09:00`, end: `${day}T10:30` }),
    await addEntry(request, { description: 'orto di sera', projectId: personal, billable: false, start: `${day}T20:00`, end: `${day}T21:00` }),
  ]
  const errors: string[] = []
  page.on('pageerror', (error) => errors.push(error.message))
  page.on('console', (message) => { if (message.type() === 'error') errors.push(message.text()) })

  const expectAll = async () => {
    await expect(personalItem(page).locator('.menu-check')).toHaveText('✓')
    for (const entry of [work, ...others, ...hidden]) await expect(page.locator(`[data-entry="${entry.id}"]`)).toBeVisible()
    await expect(page.locator(`[data-day-total="${day}"]`)).toHaveText('6:30')
    await expect(page.locator('[data-total]')).toHaveText('6:30')
    await expect(page.locator('[data-billable-total]')).toHaveText('2:00')
  }
  const expectClientsOnly = async () => {
    await expect(personalItem(page).locator('.menu-check')).toHaveText('')
    for (const entry of hidden) await expect(page.locator(`[data-entry="${entry.id}"]`)).toHaveCount(0)
    for (const entry of [work, ...others]) await expect(page.locator(`[data-entry="${entry.id}"]`)).toBeVisible()
    await expect(page.locator(`[data-day-total="${day}"]`)).toHaveText('4:00')
    await expect(page.locator('[data-total]')).toHaveText('4:00')
    await expect(page.locator(`[data-day-billable="${day}"]`)).toHaveText('2:00')
    await expect(page.locator('[data-billable-total]')).toHaveText('2:00')
  }

  // Prima apertura, senza preferenze salvate: si vede tutto, e la voce delle 20 allunga la griglia.
  await page.goto(`/?date=${day}`)
  await expectAll()
  await expect(page.locator('[data-time="20:00:00"]').first()).toBeAttached()
  const narrow = (await entryBox(page, work.id)).width

  await personalItem(page).click()
  await expectClientsOnly()
  await expect(page.locator('[data-time="19:00:00"]')).toHaveCount(0)
  // La voce di lavoro, che divideva la colonna con quella personale, la riprende tutta.
  await expect.poll(async () => (await entryBox(page, work.id)).width).toBeGreaterThan(narrow * 1.8)

  await page.reload()
  await expectClientsOnly()
  for (const name of ['Giorno', 'Mese']) {
    await page.getByRole('button', { name, exact: true }).click()
    await expectClientsOnly()
  }
  // Nel mese, oltre le quattro voci le altre stanno dietro un rimando: con le personali si contano i soli totali.
  await personalItem(page).click()
  await expect(page.locator('[data-total]')).toHaveText('6:30')
  await expect(page.locator(`[data-day-total="${day}"]`)).toHaveText('6:30')

  await page.getByRole('button', { name: 'Settimana', exact: true }).click()
  await expectAll()
  await expect(page.locator('[data-time="20:00:00"]').first()).toBeAttached()
  expect(await readEntries(request, day)).toHaveLength(6)
  expect(errors).toEqual([])
})

test('una voce personale salvata mentre le lavorazioni personali sono nascoste si registra, e un avviso dice perché non si vede', async ({ page, request }) => {
  const day = monday(22)
  await addPersonalProject(request, 'AVVISO_CASA', 'AVVISO_CASA_ORTO')
  await addBillableProject(request, 'AVVISO_LAV', 'AVVISO_LAV_SITO')
  const errors = await open(page, day, { personalEntries: false })
  const notice = page.getByText('Non si vede perché le lavorazioni personali sono nascoste.')
  const create = async (hour: number, description: string, project: RegExp) => {
    const at = await point(column(page, day), hour * 60)
    await page.mouse.click(at.x, at.y)
    await page.locator('#entry-description').fill(description)
    await page.locator('#entry-project').click()
    await page.getByRole('option', { name: project }).click()
    await page.getByRole('button', { name: 'Aggiungi' }).click()
    await expect(page.getByRole('dialog')).toHaveCount(0)
  }

  // Una voce di lavoro si vede subito, senza avviso.
  await create(9, 'lavoro visibile', /^AVVISO_LAV_SITO/)
  await expect(page.locator('.entry', { hasText: 'lavoro visibile' })).toBeVisible()
  await expect(notice).toHaveCount(0)

  await create(14, 'orto nascosto', /^AVVISO_CASA_ORTO/)
  await expect(notice).toBeVisible()
  await expect(page.locator('.entry', { hasText: 'orto nascosto' })).toHaveCount(0)
  await expect(page.locator(`[data-day-total="${day}"]`)).toHaveText('1:00')
  expect((await readEntries(request, day)).map((entry) => entry.description)).toContain('orto nascosto')
  expect(errors).toEqual([])
})

test('sul telefono «Lavorazioni personali» si sceglie dal menu, accesa per chi ha già delle preferenze salvate', async ({ page, request }) => {
  const day = monday(23)
  const personal = await addPersonalProject(request, 'TEL_CASA', 'TEL_CASA_ORTO')
  const work = await addEntry(request, { description: 'lavoro', start: `${day}T09:00`, end: `${day}T10:00` })
  const home = await addEntry(request, { description: 'orto', projectId: personal, start: `${day}T09:00`, end: `${day}T10:00` })
  await page.setViewportSize({ width: 400, height: 800 })
  const errors = await open(page, day)
  await expect(page.locator(`[data-entry="${home.id}"]`)).toBeVisible()

  await page.getByRole('button', { name: 'Menu', exact: true }).click()
  await expect(personalItem(page).locator('.menu-check')).toHaveText('✓')
  await personalItem(page).click()
  await expect(page.locator(`[data-entry="${home.id}"]`)).toHaveCount(0)
  await expect(page.locator(`[data-entry="${work.id}"]`)).toBeVisible()
  await expect(page.locator('[data-total]')).toHaveText('1:00')
  expect(errors).toEqual([])
})

test('il titolo della settimana elenca i giorni mostrati', async ({ page }) => {
  // Lunedì 30 marzo 2026: la settimana lavorativa finisce il 3 aprile, con sabato e domenica il 5.
  await open(page, monday(12))
  await expect(page.locator('.toolbar-title')).toHaveText('30 marzo – 3 aprile 2026')
  await page.getByRole('button', { name: 'Periodo successivo' }).click()
  await expect(page.locator('.toolbar-title')).toHaveText('6 – 10 aprile 2026')

  // «Solo giorni lavorativi» è acceso di norma: spegnerlo mostra anche sabato e domenica.
  await expect(page.getByRole('menuitem', { name: 'Solo giorni lavorativi' }).locator('.menu-check')).toHaveText('✓')
  await page.getByRole('menuitem', { name: 'Solo giorni lavorativi' }).click()
  await expect(page.locator('.toolbar-title')).toHaveText('6 – 12 aprile 2026')
})

test('una festività nazionale ha il nome sotto la data e la colonna su fondo proprio', async ({ page }) => {
  // Martedì 8 dicembre 2026, Immacolata; il lunedì prima è un giorno qualunque.
  const errors = await open(page, '2026-12-08')
  await expect(page.locator('.holiday-name[data-holiday="2026-12-08"]')).toHaveText('Immacolata')
  await expect(page.locator('.holiday-name')).toHaveCount(1)
  await expect(column(page, '2026-12-08')).toHaveClass(/\bholiday\b/)
  await expect(column(page, '2026-12-07')).not.toHaveClass(/\bholiday\b/)

  // La settimana di Natale ne ha due, venerdì e sabato, e il sabato si vede solo con tutti i giorni.
  await page.getByRole('button', { name: 'Periodo successivo' }).click()
  await page.getByRole('button', { name: 'Periodo successivo' }).click()
  await expect(page.locator('.holiday-name')).toHaveText(['Natale'])
  await page.getByRole('menuitem', { name: 'Solo giorni lavorativi' }).click()
  await expect(page.locator('.holiday-name')).toHaveText(['Natale', 'Santo Stefano'])
  expect(errors).toEqual([])
})

test('nel mese ogni festività ha il nome nella sua cella, e l\'MCP le elenca', async ({ page, request }) => {
  // Con tutti i giorni: Santo Stefano, nel 2026, è sabato.
  const errors = await open(page, '2026-12-15', { view: 'dayGridMonth', workingDays: false })
  await expect(page.locator('.holiday-name')).toHaveText(['Immacolata', 'Natale', 'Santo Stefano'])
  await expect(column(page, '2026-12-25')).toHaveClass(/\bholiday\b/)

  const listed = await mcp(request, 'list_holidays', { from: '2026-12-01', to: '2026-12-31' })
  expect(listed).toEqual([
    { date: '2026-12-08', name: 'Immacolata' },
    { date: '2026-12-25', name: 'Natale' },
    { date: '2026-12-26', name: 'Santo Stefano' },
  ])
  expect(errors).toEqual([])
})

test('le preferenze salvate prima del cambio si convertono: sabato e domenica accesi, righe da 5 minuti a 15', async ({ page }) => {
  await open(page, monday(12), { weekends: true, slotMinutes: 5 })
  await expect(page.locator('.toolbar-title')).toHaveText('30 marzo – 5 aprile 2026')
  await expect(page.getByRole('menuitem', { name: 'Solo giorni lavorativi' }).locator('.menu-check')).toHaveText('')
  await expect(page.getByRole('menuitem', { name: '15 min' }).locator('.menu-check')).toHaveText('✓')
  await expect(page.getByRole('menuitem', { name: '5 min', exact: true })).toHaveCount(0)
})
