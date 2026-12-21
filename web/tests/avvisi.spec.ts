// Prove in un browser vero delle funzioni che chiedono un contesto sicuro (qui 127.0.0.1, per il browser come https):
// il pallino sull'icona dell'app mentre un timer avviato dall'MCP è in corso, gli avvisi del sistema (timer acceso da
// quattro ore, nessuna voce oggi nei giorni feriali dalle 18:30, festività escluse, al più uno per caso) e «Copia riepilogo»
// nell'esportazione. Segno sull'icona e avvisi sono sostituiti da registratori su window: l'avviso vero lo mostra il
// sistema operativo, fuori dalla portata della prova; l'ora della pagina si sposta con page.clock.setFixedTime.
// Il browser senza finestra delle prove nega sempre il permesso degli avvisi, anche concesso con grantPermissions: qui il
// permesso è simulato come già concesso, e la richiesta al clic lo concede.
import { expect, test, type APIRequestContext, type Page } from '@playwright/test'

declare global {
  interface Window { badge?: string; shown?: { title: string; tag?: string }[] }
}

async function post<T>(request: APIRequestContext, path: string, data: object): Promise<T> {
  const response = await request.post(path, { data })
  expect(response.ok(), `${path}: ${await response.text()}`).toBeTruthy()
  return (await response.json()) as T
}

async function mcp(request: APIRequestContext, name: string, args: Record<string, unknown> = {}) {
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
 * Prepara la pagina prima che parta: calendario senza orario di lavoro, avvisi attivi se richiesto, registratori al
 * posto del segno sull'icona e dell'avviso del sistema. Restituisce gli errori della pagina.
 */
async function prepare(page: Page, alerts: boolean): Promise<string[]> {
  const errors: string[] = []
  page.on('pageerror', (error) => errors.push(error.message))
  page.on('console', (message) => { if (message.type() === 'error') errors.push(message.text()) })
  await page.addInitScript((enabled) => {
    localStorage.setItem('oroclocco.preferenze', JSON.stringify({ workingHours: false }))
    if (enabled) localStorage.setItem('oroclocco.avvisi', '1')
    window.badge = 'mai'
    const recorder = navigator as unknown as { setAppBadge: () => Promise<void>; clearAppBadge: () => Promise<void> }
    recorder.setAppBadge = async () => { window.badge = 'acceso' }
    recorder.clearAppBadge = async () => { window.badge = 'spento' }
    Object.defineProperty(Notification, 'permission', { get: () => 'granted' })
    Notification.requestPermission = async () => 'granted'
    window.shown = []
    ServiceWorkerRegistration.prototype.showNotification = async function (title: string, options?: NotificationOptions) {
      window.shown!.push({ title, tag: options?.tag })
    }
  }, alerts)
  return errors
}

const shownTags = (page: Page) => page.evaluate(() => window.shown!.map((notification) => notification.tag))

test.afterEach(async ({ request }) => {
  if ((await mcp(request, 'get_timer')).running) await mcp(request, 'stop_timer')
})

test('il pallino sull\'icona si accende con il timer avviato dall\'MCP e si spegne quando si ferma', async ({ page, request }) => {
  const errors = await prepare(page, false)
  await page.goto('/')
  await expect.poll(() => page.evaluate(() => window.badge)).toBe('spento')

  await mcp(request, 'start_timer', { description: 'prova del pallino' })
  await expect.poll(() => page.evaluate(() => window.badge)).toBe('acceso')
  await mcp(request, 'stop_timer')
  await expect.poll(() => page.evaluate(() => window.badge)).toBe('spento')
  expect(errors).toEqual([])
})

test('un timer acceso da più di quattro ore dà un solo avviso', async ({ page, request }) => {
  const errors = await prepare(page, true)
  await mcp(request, 'start_timer', { description: 'timer dimenticato' })
  await page.clock.setFixedTime(new Date(Date.now() + (4 * 60 + 5) * 60_000))
  await page.goto('/')
  await expect.poll(() => shownTags(page)).toContain('oroclocco-timer')
  expect(await page.evaluate(() => window.shown!.find((notification) => notification.tag === 'oroclocco-timer')?.title))
    .toBe('Timer acceso da più di 4 ore')

  // Ricaricando la pagina lo stesso timer non avvisa di nuovo.
  await page.reload()
  await expect.poll(() => page.evaluate(() => window.badge)).toBe('acceso')
  await page.waitForTimeout(500)
  expect(await shownTags(page)).not.toContain('oroclocco-timer')
  expect(errors).toEqual([])
})

test('nei giorni feriali dalle 18:30, senza voci di oggi, arriva un solo avviso; con una voce nessuno', async ({ page, request }) => {
  const errors = await prepare(page, true)
  const dayKey = () => page.evaluate(() => localStorage.getItem('oroclocco.avvisi.giorno'))

  // Mercoledì 3 marzo 2027 alle 18:45, nessuna voce.
  await page.clock.setFixedTime(new Date('2027-03-03T18:45:00+01:00'))
  await page.goto('/?date=2027-03-03')
  await expect.poll(() => shownTags(page)).toEqual(['oroclocco-giorno'])
  await page.reload()
  await expect.poll(dayKey).toBe('2027-03-03')
  await page.waitForTimeout(500)
  expect(await shownTags(page)).toEqual([])

  // Giovedì 4 marzo 2027 con una voce: nessun avviso. Alle 18:00 il controllo non parte nemmeno.
  await post(request, '/api/entries', { description: 'già registrata', start: '2027-03-04T09:00', end: '2027-03-04T10:00' })
  await page.clock.setFixedTime(new Date('2027-03-04T18:00:00+01:00'))
  await page.reload()
  await page.waitForTimeout(500)
  expect(await dayKey()).toBe('2027-03-03')
  await page.clock.setFixedTime(new Date('2027-03-04T18:40:00+01:00'))
  await page.reload()
  await expect.poll(dayKey).toBe('2027-03-04')
  expect(await shownTags(page)).toEqual([])
  expect(errors).toEqual([])
})

test('in una festività nazionale infrasettimanale l\'avviso delle 18:30 non arriva', async ({ page }) => {
  const errors = await prepare(page, true)
  // Mercoledì 8 dicembre 2027, Immacolata, alle 18:45, nessuna voce: il controllo si fa e tace.
  await page.clock.setFixedTime(new Date('2027-12-08T18:45:00+01:00'))
  await page.goto('/?date=2027-12-08')
  await expect.poll(() => page.evaluate(() => localStorage.getItem('oroclocco.avvisi.giorno'))).toBe('2027-12-08')
  expect(await shownTags(page)).toEqual([])
  expect(errors).toEqual([])
})

test('senza attivarli dal menu non arriva nessun avviso, e attivandoli il menu lo dice', async ({ page }) => {
  const errors = await prepare(page, false)
  await page.clock.setFixedTime(new Date('2027-03-10T19:00:00+01:00'))
  await page.goto('/?date=2027-03-10')
  await expect.poll(() => page.evaluate(() => window.badge)).toBe('spento')
  await page.waitForTimeout(500)
  expect(await shownTags(page)).toEqual([])

  // Sullo schermo largo il menu laterale è aperto di norma.
  await page.getByRole('menuitem', { name: 'Mostra gli avvisi' }).click()
  await expect(page.getByText('Avvisi attivi su questo dispositivo')).toBeVisible()
  await expect.poll(() => shownTags(page)).toEqual(['oroclocco-giorno'])
  await expect(page.getByRole('menuitem', { name: 'Mostra gli avvisi' })).toContainText('✓')
  expect(errors).toEqual([])
})

test('«Copia riepilogo» mette negli appunti periodo, ore e importi dei progetti spuntati', async ({ page, context, request }) => {
  await context.grantPermissions(['clipboard-read', 'clipboard-write'])
  const owner = await post<{ id: number }>(request, '/api/clients', { name: 'CLCOPIA', fullName: 'Cliente da copiare' })
  const alpha = await post<{ id: number }>(request, '/api/projects', { name: 'CLCOPIA_A', fullName: 'Analisi', clientId: owner.id, hourlyRateCents: 5000, billable: true })
  const beta = await post<{ id: number }>(request, '/api/projects', { name: 'CLCOPIA_B', clientId: owner.id, hourlyRateCents: 4000, billable: true })
  await post(request, '/api/entries', { description: 'studio', projectId: alpha.id, billable: true, start: '2023-05-02T09:00', end: '2023-05-02T11:30' })
  await post(request, '/api/entries', { description: 'escluso', projectId: beta.id, billable: true, start: '2023-05-03T09:00', end: '2023-05-03T10:00' })
  const errors = await prepare(page, false)
  await page.goto('/')

  await page.getByRole('menuitem', { name: 'Esportazione', exact: true }).click()
  await page.getByRole('button', { name: 'Dal… al…' }).click()
  await page.locator('#billing-from').fill('2023-05-01')
  await page.locator('#billing-to').fill('2023-05-31')
  await page.locator('#billing-client').click()
  await page.getByRole('option', { name: /CLCOPIA/ }).click()
  await page.locator('[data-project="CLCOPIA_B"]').getByRole('checkbox').uncheck()
  await page.getByRole('button', { name: 'Copia riepilogo' }).click()
  await expect(page.getByText('Riepilogo copiato')).toBeVisible()

  // Windows trasforma gli a capo negli appunti: si confronta il testo con gli a capo semplici.
  expect((await page.evaluate(() => navigator.clipboard.readText())).replace(/\r\n/g, '\n')).toBe([
    'Ore: 01/05/2023 – 31/05/2023',
    '',
    'CLCOPIA — Cliente da copiare',
    '- CLCOPIA_A — Analisi: 2:30 ore, 125,00 €',
    '',
    'Totale: 2:30 ore, 125,00 €',
  ].join('\n'))
  expect(errors).toEqual([])
})
