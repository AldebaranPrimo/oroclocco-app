// Prove dell'interfaccia dal vivo in un browser vero: una modifica arrivata da un'altra strada (l'API chiamata dalla
// prova, l'MCP) compare nelle pagine aperte senza ricaricarle, e non fa perdere ciò che si sta facendo: la finestra della
// voce compilata a metà, le spunte e le descrizioni aperte dell'esportazione, la scheda al passaggio del mouse.
// La pagina non si ricarica: lo conferma un segno lasciato su window, che una ricarica cancellerebbe. In più: il numero
// della versione in fondo al menu laterale e la striscia che invita a ricaricare quando il server ne annuncia un altro.
import { expect, test, type APIRequestContext, type Page } from '@playwright/test'

// Settimane e mesi propri di queste prove: il database è condiviso per tutta l'esecuzione.
const monday = (n: number) => new Date(Date.UTC(2026, 0, 5 + n * 7)).toISOString().slice(0, 10)

interface Entry { id: number; description: string }

declare global {
  interface Window { liveSources?: number; liveReady?: boolean; sameDocument?: boolean }
}

async function post<T>(request: APIRequestContext, path: string, data: object): Promise<T> {
  const response = await request.post(path, { data })
  expect(response.ok(), `${path}: ${await response.text()}`).toBeTruthy()
  return (await response.json()) as T
}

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

/**
 * Apre la pagina all'indirizzo indicato e aspetta che la connessione dal vivo sia iscritta (primo «ping» del servizio):
 * solo da lì in poi nessuna modifica sfugge. Conta le connessioni aperte e lascia il segno che una ricarica cancellerebbe.
 */
async function openLive(page: Page, path: string, preferences: object = {}): Promise<string[]> {
  const errors: string[] = []
  page.on('pageerror', (error) => errors.push(error.message))
  page.on('console', (message) => { if (message.type() === 'error') errors.push(message.text()) })
  await page.addInitScript((saved) => {
    localStorage.setItem('oroclocco.preferenze', JSON.stringify(saved))
    const Original = window.EventSource
    window.EventSource = class extends Original {
      constructor(url: string | URL, init?: EventSourceInit) {
        super(url, init)
        window.liveSources = (window.liveSources ?? 0) + 1
        this.addEventListener('ping', () => { window.liveReady = true })
      }
    }
  }, { workingHours: false, ...preferences })
  await page.goto(path)
  await page.waitForFunction(() => window.liveReady === true)
  await page.evaluate(() => { window.sameDocument = true })
  return errors
}

/** Verifica che la pagina non sia stata ricaricata e che ci sia una sola connessione dal vivo. */
async function expectSameDocument(page: Page): Promise<void> {
  expect(await page.evaluate(() => window.sameDocument)).toBe(true)
  expect(await page.evaluate(() => window.liveSources)).toBe(1)
}

async function goTo(page: Page, label: string): Promise<void> {
  await page.getByRole('menuitem', { name: label, exact: true }).click()
  await expect(page.getByRole('heading', { name: label, exact: true })).toBeVisible()
}

test('dopo un 502 sugli avvisi, come quello di un proxy durante un aggiornamento, la pagina si ricollega e rilegge da sola', async ({ page, request }) => {
  const day = monday(30)
  // Il primo collegamento riceve 502, come quando il servizio si riavvia dietro un proxy; i successivi passano.
  let calls = 0
  let firstRefused!: () => void
  const refused = new Promise<void>((resolve) => { firstRefused = resolve })
  await page.route('**/api/events', async (route) => {
    calls++
    if (calls === 1) {
      await route.fulfill({ status: 502, body: 'Bad Gateway' })
      firstRefused()
      return
    }
    await route.continue()
  })
  await page.addInitScript(() => localStorage.setItem('oroclocco.preferenze', JSON.stringify({ workingHours: false })))
  await page.goto(`/?date=${day}`)
  await expect(page.locator(`[data-day-total="${day}"]`)).toHaveText('0:00')
  await refused
  await page.evaluate(() => { window.sameDocument = true })

  // Una voce scritta mentre la pagina è scollegata compare quando il collegamento torna, senza ricaricare.
  const entry = await post<Entry>(request, '/api/entries', { description: 'scritta durante il riavvio', start: `${day}T09:00`, end: `${day}T10:00` })
  await expect(page.locator(`[data-entry="${entry.id}"]`)).toContainText('scritta durante il riavvio', { timeout: 15000 })
  expect(calls).toBeGreaterThan(1)

  // E da lì gli avvisi arrivano di nuovo.
  const next = await post<Entry>(request, '/api/entries', { description: 'dopo il ritorno', start: `${day}T11:00`, end: `${day}T12:00` })
  await expect(page.locator(`[data-entry="${next.id}"]`)).toContainText('dopo il ritorno')
  expect(await page.evaluate(() => window.sameDocument)).toBe(true)
})

test('con il collegamento interrotto da più di 5 secondi compare la striscia rossa, che sparisce quando torna', async ({ page }) => {
  const errors: string[] = []
  page.on('pageerror', (error) => errors.push(error.message))
  page.on('console', (message) => { if (message.type() === 'error') errors.push(message.text()) })
  // Il server degli avvisi risponde 502, come un proxy mentre il servizio è fermo.
  await page.route('**/api/events', (route) => route.fulfill({ status: 502, body: 'Bad Gateway' }))
  await page.goto(`/?date=${monday(31)}`)
  await page.locator('[data-date]').first().waitFor()
  // Prima dei 5 secondi nessuna striscia: un'interruzione breve non si segnala.
  await expect(page.locator('[data-offline-bar]')).toHaveCount(0)
  await expect(page.locator('[data-offline-bar]')).toContainText('Collegamento con il server interrotto', { timeout: 15000 })
  await expect(page.locator('[data-offline-bar]').getByRole('button', { name: 'Ricarica' })).toBeVisible()

  // Il server torna: la striscia sparisce da sola.
  await page.unroute('**/api/events')
  await expect(page.locator('[data-offline-bar]')).toHaveCount(0, { timeout: 30000 })
  expect(errors.filter((error) => !error.includes('502') && !error.includes('ERR_INTERNET_DISCONNECTED'))).toEqual([])
})

test('il calendario mostra una voce creata dall\'API e toglie quella cancellata, senza ricaricare', async ({ page, request }) => {
  const day = monday(14)
  const errors = await openLive(page, `/?date=${day}`)

  const entry = await post<Entry>(request, '/api/entries', { description: 'arrivata da fuori', start: `${day}T09:00`, end: `${day}T10:00` })
  await expect(page.locator(`[data-entry="${entry.id}"]`)).toContainText('arrivata da fuori')
  await expect(page.locator(`[data-day-total="${day}"]`)).toHaveText('1:00')

  expect((await request.delete(`/api/entries/${entry.id}`)).ok()).toBeTruthy()
  await expect(page.locator(`[data-entry="${entry.id}"]`)).toHaveCount(0)
  await expect(page.locator(`[data-day-total="${day}"]`)).toHaveText('0:00')
  await expectSameDocument(page)
  expect(errors).toEqual([])
})

test('la pagina «Anagrafica progetti» mostra i progetti creati dall\'API e dall\'MCP', async ({ page, request }) => {
  const errors = await openLive(page, `/?date=${monday(15)}`)
  await goTo(page, 'Anagrafica progetti')

  await post(request, '/api/projects', { name: 'VIVO_API', fullName: 'Creato dall\'API' })
  await expect(page.locator('[data-project="VIVO_API"]')).toContainText('Creato dall\'API')
  await mcp(request, 'add_project', { name: 'VIVO_MCP' })
  await expect(page.locator('[data-project="VIVO_MCP"]')).toBeVisible()
  await expectSameDocument(page)
  expect(errors).toEqual([])
})

test('nell\'esportazione una voce nuova cambia i totali e le spunte e le descrizioni aperte restano', async ({ page, request }) => {
  const owner = await post<{ id: number }>(request, '/api/clients', { name: 'CLVIVO' })
  const alpha = await post<{ id: number }>(request, '/api/projects', { name: 'CLVIVO_A', clientId: owner.id, hourlyRateCents: 5000, billable: true })
  const beta = await post<{ id: number }>(request, '/api/projects', { name: 'CLVIVO_B', clientId: owner.id, hourlyRateCents: 4000, billable: true })
  await post(request, '/api/entries', { description: 'analisi', projectId: alpha.id, billable: true, start: '2024-03-04T09:00', end: '2024-03-04T11:00' })
  await post(request, '/api/entries', { description: 'verifiche', projectId: beta.id, billable: true, start: '2024-03-05T09:00', end: '2024-03-05T10:00' })
  const errors = await openLive(page, '/')

  await goTo(page, 'Esportazione')
  await page.getByRole('button', { name: 'Dal… al…' }).click()
  await page.locator('#billing-from').fill('2024-03-01')
  await page.locator('#billing-to').fill('2024-03-31')
  await page.locator('#billing-client').click()
  await page.getByRole('option', { name: 'CLVIVO', exact: true }).click()
  const rowA = page.locator('[data-project="CLVIVO_A"]')
  const rowB = page.locator('[data-project="CLVIVO_B"]')
  await expect(rowA).toBeVisible()
  await rowB.getByRole('checkbox').uncheck()
  await rowA.getByRole('button', { name: 'Descrizioni di CLVIVO_A' }).click()
  await expect(page.locator('tr.billing-line', { hasText: 'analisi' })).toBeVisible()
  await expect(page.locator('[data-selected-hours]')).toHaveText('2:00')
  await expect(page.locator('[data-selected-amount]')).toHaveText('100,00 €')

  await post(request, '/api/entries', { description: 'rilascio', projectId: alpha.id, billable: true, start: '2024-03-06T09:00', end: '2024-03-06T10:00' })
  await expect(page.locator('[data-selected-hours]')).toHaveText('3:00')
  await expect(page.locator('[data-selected-amount]')).toHaveText('150,00 €')
  await expect(rowB).toHaveClass(/excluded/)
  await expect(rowB.getByRole('checkbox')).not.toBeChecked()
  await expect(page.locator('tr.billing-line', { hasText: 'rilascio' })).toBeVisible()
  await expect(page.locator('#billing-from')).toHaveValue('2024-03-01')

  // Un progetto comparso nel frattempo arriva spuntato.
  const gamma = await post<{ id: number }>(request, '/api/projects', { name: 'CLVIVO_C', clientId: owner.id, hourlyRateCents: 6000, billable: true })
  await post(request, '/api/entries', { description: 'collaudo', projectId: gamma.id, billable: true, start: '2024-03-07T09:00', end: '2024-03-07T10:00' })
  await expect(page.locator('[data-project="CLVIVO_C"]').getByRole('checkbox')).toBeChecked()
  await expect(page.locator('[data-selected-amount]')).toHaveText('210,00 €')
  await expect(rowB.getByRole('checkbox')).not.toBeChecked()
  await expectSameDocument(page)
  expect(errors).toEqual([])
})

test('la finestra della voce compilata a metà resta aperta con ciò che si è scritto, e le tendine si aggiornano', async ({ page, request }) => {
  const day = monday(16)
  const errors = await openLive(page, `/?date=${day}`)
  const lane = page.locator(`[data-date="${day}"]`).last()
  await lane.evaluate((element) => {
    const box = element.getBoundingClientRect()
    window.scrollTo(0, box.top + window.scrollY + box.height * (14 / 24) - 450)
  })
  const box = (await lane.boundingBox())!
  await page.mouse.click(box.x + box.width / 2, box.y + box.height * (14 / 24) + 1)
  await expect(page.getByRole('dialog')).toContainText('Nuova voce')
  await page.locator('#entry-description').fill('scritta a metà')

  await post(request, '/api/projects', { name: 'VIVO_TENDINA' })
  const other = await post<Entry>(request, '/api/entries', { description: 'nel frattempo', start: `${day}T09:00`, end: `${day}T10:00` })
  await expect(page.locator(`[data-entry="${other.id}"]`)).toBeAttached()
  await expect(page.getByRole('dialog')).toContainText('Nuova voce')
  await expect(page.locator('#entry-description')).toHaveValue('scritta a metà')
  await expect(page.locator('#entry-start')).toHaveValue('14:00')

  await page.locator('#entry-project').click()
  await page.getByRole('option', { name: 'VIVO_TENDINA', exact: true }).click()
  await expect(page.locator('#entry-description')).toHaveValue('scritta a metà')
  await page.getByRole('button', { name: 'Aggiungi' }).click()
  await expect(page.getByRole('dialog')).toHaveCount(0)
  await expect(page.locator('.entry', { hasText: 'scritta a metà' })).toContainText('VIVO_TENDINA')
  await expectSameDocument(page)
  expect(errors).toEqual([])
})

test('la scheda al passaggio del mouse resta ferma a una rilettura e si chiude se la sua voce sparisce', async ({ page, request }) => {
  const day = monday(17)
  const hovered = await post<Entry>(request, '/api/entries', { description: 'sotto il mouse', start: `${day}T09:00`, end: `${day}T11:00` })
  const errors = await openLive(page, `/?date=${day}`)
  await page.locator(`[data-entry="${hovered.id}"]`).hover()
  const card = page.locator('[data-entry-card]')
  await expect(card).toContainText('sotto il mouse')
  // Conta ogni volta che la scheda sparisce o si nasconde, anche per un attimo.
  await page.evaluate(() => {
    const counter = window as unknown as { cardGone: number }
    counter.cardGone = 0
    new MutationObserver(() => {
      const shown = document.querySelector<HTMLElement>('[data-entry-card]')
      if (!shown || shown.style.visibility === 'hidden') counter.cardGone++
    }).observe(document.body, { childList: true, subtree: true, attributes: true, attributeFilter: ['style'] })
  })

  const other = await post<Entry>(request, '/api/entries', { description: 'accanto', start: `${day}T14:00`, end: `${day}T15:00` })
  await expect(page.locator(`[data-entry="${other.id}"]`)).toBeVisible()
  await expect(card).toContainText('sotto il mouse')
  expect(await page.evaluate(() => (window as unknown as { cardGone: number }).cardGone)).toBe(0)

  expect((await request.delete(`/api/entries/${hovered.id}`)).ok()).toBeTruthy()
  await expect(card).toHaveCount(0)
  expect(errors).toEqual([])
})

test('la versione si vede in fondo al menu e, se il server ne annuncia un\'altra, una striscia invita a ricaricare', async ({ page }) => {
  // Servizio e pagina compilati per le prove sono entrambi «sviluppo»: nessuna striscia.
  const errors = await openLive(page, '/')
  const version = page.locator('[data-app-menu] [data-app-version]')
  await expect(version).toHaveText('Versione sviluppo')
  // In fondo alla colonna: sotto l'ultima voce del menu.
  const lastItem = (await page.getByRole('menuitem').last().boundingBox())!
  expect((await version.boundingBox())!.y).toBeGreaterThan(lastItem.y + lastItem.height)
  await expect(page.locator('[data-update-bar]')).toHaveCount(0)

  // Un servizio aggiornato annuncia un altro numero nel suo ping.
  await page.route('**/api/events', (route) => route.fulfill({
    status: 200,
    headers: { 'Content-Type': 'text/event-stream', 'Cache-Control': 'no-cache' },
    body: 'event: ping\ndata: 99\n\n',
  }))
  await page.reload()
  await expect(page.locator('[data-update-bar]')).toContainText('Sul server c\'è la versione 99')
  await expect(page.getByRole('button', { name: 'Ricarica' })).toBeVisible()
  expect(errors).toEqual([])
})
