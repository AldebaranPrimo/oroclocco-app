// Prove dei colori in un browser vero: il colore scelto per un cliente è la banda delle sue voci nel calendario e la base
// delle sfumature dei suoi progetti; un colore proprio cambia il fondo del progetto ma non la banda, e togliendolo il
// progetto torna alla sfumatura, anche nel calendario aperto in un'altra scheda, senza ricaricarlo; «Usa il colore
// automatico» toglie il colore scelto del cliente. I colori si confrontano sugli attributi data-client-color e
// data-project-color ('#RRGGBB' in maiuscolo), non sullo stile calcolato. I dati si preparano dall'API e gli esiti si
// controllano anche leggendo l'API.
import { expect, test, type APIRequestContext, type Page } from '@playwright/test'

// Settimane proprie di queste prove: il database è condiviso per tutta l'esecuzione.
const monday = (n: number) => new Date(Date.UTC(2026, 0, 5 + n * 7)).toISOString().slice(0, 10)

interface SavedClient { id: number; name: string; color: string; effectiveColor: string }
interface SavedProject { id: number; name: string; color: string; effectiveColor: string; clientColor: string }
interface Entry { id: number }

declare global {
  interface Window { colorsLiveReady?: boolean; colorsSameDocument?: boolean }
}

const hex = (color: string) => color.toUpperCase()

async function post<T>(request: APIRequestContext, path: string, data: object): Promise<T> {
  const response = await request.post(path, { data })
  expect(response.ok(), `${path}: ${await response.text()}`).toBeTruthy()
  return (await response.json()) as T
}

/** Legge dall'API il cliente con la sigla indicata, archiviati compresi. */
async function readClient(request: APIRequestContext, name: string): Promise<SavedClient> {
  const clients = await (await request.get('/api/clients?includeArchived=true')).json() as SavedClient[]
  const found = clients.find((client) => client.name === name)
  expect(found, `cliente ${name}`).toBeDefined()
  return found!
}

/** Legge dall'API il progetto con la sigla indicata, archiviati compresi. */
async function readProject(request: APIRequestContext, name: string): Promise<SavedProject> {
  const projects = await (await request.get('/api/projects?includeArchived=true')).json() as SavedProject[]
  const found = projects.find((project) => project.name === name)
  expect(found, `progetto ${name}`).toBeDefined()
  return found!
}

/** Raccoglie gli errori della pagina. */
function collectErrors(page: Page): string[] {
  const errors: string[] = []
  page.on('pageerror', (error) => errors.push(error.message))
  page.on('console', (message) => { if (message.type() === 'error') errors.push(message.text()) })
  return errors
}

/**
 * Apre il calendario sul giorno indicato, con tutte le 24 ore, e aspetta che la connessione dal vivo sia iscritta (primo
 * «ping» del servizio): da lì in poi nessuna modifica sfugge.
 */
async function openCalendar(page: Page, day: string): Promise<string[]> {
  const errors = collectErrors(page)
  await page.addInitScript(() => {
    localStorage.setItem('oroclocco.preferenze', JSON.stringify({ workingHours: false }))
    const Original = window.EventSource
    window.EventSource = class extends Original {
      constructor(url: string | URL, init?: EventSourceInit) {
        super(url, init)
        this.addEventListener('ping', () => { window.colorsLiveReady = true })
      }
    }
  })
  await page.goto(`/?date=${day}`)
  await page.waitForFunction(() => window.colorsLiveReady === true)
  return errors
}

/** Passa a un'altra pagina dal menu laterale, aperto di norma sullo schermo largo, e aspetta il suo titolo. */
async function goTo(page: Page, label: string): Promise<void> {
  await page.getByRole('menuitem', { name: label, exact: true }).click()
  await expect(page.getByRole('heading', { name: label, exact: true })).toBeVisible()
}

/** Torna al calendario dal menu laterale: riparte dal giorno dell'indirizzo. */
async function backToCalendar(page: Page): Promise<void> {
  await page.getByRole('menuitem', { name: 'Calendario', exact: true }).click()
  await page.locator('[data-date]').first().waitFor()
}

test('il colore scelto in «Clienti» è la banda delle voci e la base delle sfumature dei progetti', async ({ page, request }) => {
  const day = monday(18)
  const client = 'CLRBANDA'
  const owner = await post<{ id: number }>(request, '/api/clients', { name: client })
  const alpha = await post<{ id: number }>(request, '/api/projects', { name: `${client}_A`, clientId: owner.id, billable: true })
  const beta = await post<{ id: number }>(request, '/api/projects', { name: `${client}_B`, clientId: owner.id, billable: false })
  const paid = await post<Entry>(request, '/api/entries', { description: 'fondo pieno', projectId: alpha.id, billable: true, start: `${day}T09:00`, end: `${day}T10:00` })
  const free = await post<Entry>(request, '/api/entries', { description: 'tratteggiata', projectId: beta.id, billable: false, start: `${day}T11:00`, end: `${day}T12:00` })
  const errors = await openCalendar(page, day)

  await goTo(page, 'Clienti')
  const row = page.locator(`[data-client="${client}"]`)
  await expect(row).toContainText('automatico')
  await row.getByRole('button', { name: client, exact: true }).click()
  await expect(page.getByRole('dialog')).toContainText('È la banda delle voci nel calendario e la base delle sfumature dei progetti.')
  await page.locator('#client-color').fill('#1e88e5')
  await page.getByRole('button', { name: 'Salva' }).click()
  await expect(page.getByRole('dialog')).toHaveCount(0)
  await expect(row.locator('[data-client-color]')).toHaveAttribute('data-client-color', '#1E88E5')
  await expect(row).not.toContainText('automatico')
  expect(hex((await readClient(request, client)).color)).toBe('#1E88E5')

  // Due progetti dello stesso cliente senza colore proprio: stessa banda, sfumature diverse, calcolate dal servizio.
  await goTo(page, 'Anagrafica progetti')
  const swatchA = page.locator(`[data-project="${client}_A"] [data-project-color]`)
  const swatchB = page.locator(`[data-project="${client}_B"] [data-project-color]`)
  await expect(swatchA).toHaveAttribute('data-client-color', '#1E88E5')
  await expect(swatchB).toHaveAttribute('data-client-color', '#1E88E5')
  const savedA = await readProject(request, `${client}_A`)
  const savedB = await readProject(request, `${client}_B`)
  expect(savedA.color).toBe('')
  expect(savedB.color).toBe('')
  expect(hex(savedA.clientColor)).toBe('#1E88E5')
  expect(hex(savedB.clientColor)).toBe('#1E88E5')
  const shadeA = hex(savedA.effectiveColor)
  const shadeB = hex(savedB.effectiveColor)
  expect(shadeA).toMatch(/^#[0-9A-F]{6}$/)
  expect(shadeB).toMatch(/^#[0-9A-F]{6}$/)
  expect(shadeA).not.toBe(shadeB)
  await expect(swatchA).toHaveAttribute('data-project-color', shadeA)
  await expect(swatchB).toHaveAttribute('data-project-color', shadeB)

  await backToCalendar(page)
  const paidBlock = page.locator(`[data-entry="${paid.id}"]`)
  const freeBlock = page.locator(`[data-entry="${free.id}"]`)
  await expect(paidBlock).toHaveAttribute('data-client-color', '#1E88E5')
  await expect(freeBlock).toHaveAttribute('data-client-color', '#1E88E5')
  await expect(paidBlock).toHaveAttribute('data-project-color', shadeA)
  await expect(freeBlock).toHaveAttribute('data-project-color', shadeB)
  await expect(paidBlock).toHaveClass(/entry-billable/)
  await expect(freeBlock).toHaveClass(/entry-unbillable/)
  expect(errors).toEqual([])
})

test('un colore proprio cambia il fondo ma non la banda, e «Torna alla sfumatura del cliente» lo toglie, anche nel calendario aperto', async ({ context, page, request }) => {
  const day = monday(19)
  const client = 'CLRPROPRIO'
  const name = `${client}_SITO`
  const owner = await post<{ id: number }>(request, '/api/clients', { name: client, color: '#E53935' })
  const created = await post<{ id: number }>(request, '/api/projects', { name, clientId: owner.id, billable: true })
  const project = await readProject(request, name)
  expect(project.color).toBe('')
  expect(hex(project.clientColor)).toBe('#E53935')
  const shade = hex(project.effectiveColor)
  const entry = await post<Entry>(request, '/api/entries', { description: 'colori', projectId: created.id, billable: true, start: `${day}T09:00`, end: `${day}T10:00` })
  const errors = await openCalendar(page, day)
  // Segno che una ricarica della pagina cancellerebbe.
  await page.evaluate(() => { window.colorsSameDocument = true })
  const block = page.locator(`[data-entry="${entry.id}"]`)
  await expect(block).toHaveAttribute('data-client-color', '#E53935')
  await expect(block).toHaveAttribute('data-project-color', shade)

  // Il colore si cambia in un'altra scheda; il calendario resta aperto nella prima e si ridipinge da solo.
  const admin = await context.newPage()
  const adminErrors = collectErrors(admin)
  await admin.goto('/')
  await goTo(admin, 'Anagrafica progetti')
  const row = admin.locator(`[data-project="${name}"]`)
  const swatch = row.locator('[data-project-color]')
  await expect(swatch).toHaveAttribute('data-project-color', shade)
  await expect(swatch).toHaveAttribute('data-client-color', '#E53935')

  await row.getByRole('button', { name, exact: true }).click()
  const dialog = admin.getByRole('dialog')
  await expect(dialog.getByText('sfumatura del cliente', { exact: true })).toBeVisible()
  await expect(admin.locator('#project-color')).toHaveCount(0)
  await dialog.getByRole('button', { name: 'Scegli un colore' }).click()
  await admin.locator('#project-color').fill('#00897b')
  await admin.getByRole('button', { name: 'Salva' }).click()
  await expect(dialog).toHaveCount(0)
  await expect(swatch).toHaveAttribute('data-project-color', '#00897B')
  await expect(swatch).toHaveAttribute('data-client-color', '#E53935')
  expect(hex((await readProject(request, name)).color)).toBe('#00897B')
  await expect(block).toHaveAttribute('data-project-color', '#00897B')
  await expect(block).toHaveAttribute('data-client-color', '#E53935')

  await row.getByRole('button', { name, exact: true }).click()
  await expect(admin.locator('#project-color')).toHaveValue('#00897b')
  await dialog.getByRole('button', { name: 'Torna alla sfumatura del cliente' }).click()
  await expect(dialog.getByText('sfumatura del cliente', { exact: true })).toBeVisible()
  await expect(admin.locator('#project-color')).toHaveCount(0)
  await admin.getByRole('button', { name: 'Salva' }).click()
  await expect(dialog).toHaveCount(0)
  await expect(swatch).toHaveAttribute('data-project-color', shade)
  expect((await readProject(request, name)).color).toBe('')
  await expect(block).toHaveAttribute('data-project-color', shade)
  await expect(block).toHaveAttribute('data-client-color', '#E53935')
  expect(await page.evaluate(() => window.colorsSameDocument)).toBe(true)
  expect(errors).toEqual([])
  expect(adminErrors).toEqual([])
})

test('«Usa il colore automatico» toglie il colore scelto del cliente e l\'elenco lo segna «automatico»', async ({ page, request }) => {
  const client = 'CLRAUTO'
  await post(request, '/api/clients', { name: client, color: '#8E24AA' })
  const errors = collectErrors(page)
  await page.goto('/')
  await goTo(page, 'Clienti')
  const row = page.locator(`[data-client="${client}"]`)
  const swatch = row.locator('[data-client-color]')
  await expect(swatch).toHaveAttribute('data-client-color', '#8E24AA')
  await expect(row).not.toContainText('automatico')

  await row.getByRole('button', { name: client, exact: true }).click()
  const dialog = page.getByRole('dialog')
  await expect(page.locator('#client-color')).toHaveValue('#8e24aa')
  await dialog.getByRole('button', { name: 'Usa il colore automatico' }).click()
  await expect(dialog.getByText('automatico', { exact: true })).toBeVisible()
  await expect(dialog.getByRole('button', { name: 'Usa il colore automatico' })).toHaveCount(0)
  await page.getByRole('button', { name: 'Salva' }).click()
  await expect(dialog).toHaveCount(0)

  await expect(row).toContainText('automatico')
  const saved = await readClient(request, client)
  expect(saved.color).toBe('')
  expect(saved.effectiveColor).toMatch(/^#[0-9A-F]{6}$/i)
  await expect(swatch).toHaveAttribute('data-client-color', hex(saved.effectiveColor))
  expect(errors).toEqual([])
})
