// Prove delle pagine «Ore macchina» e «Cartelle di lavoro» in un browser vero. Le sessioni di Claude si preparano con
// POST /api/machine-hours/sessions, come fa lo script, e le voci con l'API delle voci. Si verificano il confronto per
// giorno e progetto con i totali del periodo, il segno e il filtro dei giorni «scoperti», le cartelle non abbinate e il
// loro abbinamento, la cartella con due progetti (riga di gruppo, aggiungere e togliere un progetto), i progetti personali
// mai scoperti, le cartelle temporanee (mai abbinate, anomalia se usate in più giorni, titoli delle sessioni, segno
// «ignorata»), i giorni scoperti ignorati (segno «ignorato», filtro per cartella dell'API), la finestra delle sessioni con la
// cancellazione, la rilettura dal vivo e l'assenza di scorrimento di lato a
// 1280 e a 400 px. Ogni prova usa mesi del 2019, che le altre prove non toccano, e nomi propri: il database è
// condiviso per tutta l'esecuzione.
import { expect, test, type APIRequestContext, type Page } from '@playwright/test'

async function post<T>(request: APIRequestContext, path: string, data: object): Promise<T> {
  const response = await request.post(path, { data })
  expect(response.ok(), `${path}: ${await response.text()}`).toBeTruthy()
  return (await response.json()) as T
}

/** Registra una sessione di Claude con un solo intervallo, orari in UTC («2019-02-03T09:00:00Z»), e il titolo se c'è. */
const session = (request: APIRequestContext, id: string, folder: string, start: string, end: string, gitBranch = 'main', title?: string) =>
  post(request, '/api/machine-hours/sessions', { sessions: [{ sessionId: id, folder, gitBranch, intervals: [{ start, end }], scriptVersion: '1', title }] })

/** Chiamata che non restituisce dati (204), con il corpo JSON indicato. */
async function send(request: APIRequestContext, method: 'POST' | 'DELETE', path: string, data: object): Promise<void> {
  const response = await request.fetch(path, { method, data })
  expect(response.status(), `${path}: ${await response.text()}`).toBe(204)
}

/** Cliente e progetto nuovi; restituisce l'id del progetto. */
async function addProject(request: APIRequestContext, client: string, project: string): Promise<number> {
  const owner = await post<{ id: number }>(request, '/api/clients', { name: client })
  return (await post<{ id: number }>(request, '/api/projects', { name: project, clientId: owner.id })).id
}

/** Apre l'applicazione e raccoglie gli errori della pagina. */
async function start(page: Page): Promise<string[]> {
  const errors: string[] = []
  page.on('pageerror', (error) => errors.push(error.message))
  page.on('console', (message) => { if (message.type() === 'error') errors.push(message.text()) })
  await page.goto('/')
  return errors
}

/** Passa alla pagina «Ore macchina» dal menu e sceglie il periodo indicato. */
async function openMachineHours(page: Page, from: string, to: string): Promise<void> {
  await page.getByRole('menuitem', { name: 'Ore macchina', exact: true }).click()
  await expect(page.getByRole('heading', { name: 'Ore macchina', exact: true })).toBeVisible()
  await page.getByRole('button', { name: 'Dal… al…' }).click()
  await page.locator('#machine-from').fill(from)
  await page.locator('#machine-to').fill(to)
}

/** Selettore di un attributo che vale un percorso di Windows: nel selettore CSS le barre rovesciate vanno raddoppiate. */
const withPath = (attribute: string, path: string) => `[${attribute}="${path.replaceAll('\\', '\\\\')}"]`

const scrollsSideways = (page: Page) =>
  page.evaluate(() => document.documentElement.scrollWidth > document.documentElement.clientWidth)

test('il confronto mostra ore macchina, ore uomo e sessioni per giorno, i totali e i giorni scoperti, che si possono filtrare', async ({ page, request }) => {
  const projectId = await addProject(request, 'CLMAC', 'MAC_ALFA')
  await post(request, '/api/machine-hours/folders', { folder: 'C:\\prove\\mac-alfa', projectId })
  // 3 febbraio: 1:30 di Claude in due sessioni parallele (unione), 1:00 di ore uomo. 4 febbraio: 0:40 e nessuna ora uomo.
  await session(request, 'mac-a1', 'C:\\prove\\mac-alfa', '2019-02-03T09:00:00Z', '2019-02-03T10:30:00Z')
  await session(request, 'mac-a2', 'c:/prove/mac-alfa/web', '2019-02-03T09:30:00Z', '2019-02-03T10:00:00Z')
  await session(request, 'mac-a3', 'C:\\prove\\mac-alfa', '2019-02-04T09:00:00Z', '2019-02-04T09:40:00Z')
  await session(request, 'mac-x1', 'C:\\prove\\mac-ignota', '2019-02-04T10:00:00Z', '2019-02-04T10:20:00Z')
  await post(request, '/api/entries', { description: 'lavoro', projectId, start: '2019-02-03T10:00', end: '2019-02-03T11:00' })
  const errors = await start(page)
  await openMachineHours(page, '2019-02-01', '2019-02-28')

  const total = page.locator('[data-total="MAC_ALFA"]')
  await expect(total.locator('[data-machine]')).toHaveText('2:10')
  await expect(total.locator('[data-human]')).toHaveText('1:00')
  await expect(total.locator('[data-uncovered-days]')).toHaveText('1')

  const covered = page.locator('[data-day="2019-02-03"] [data-line="MAC_ALFA"]')
  await expect(covered.locator('[data-sessions]')).toHaveText('2')
  await expect(covered.locator('[data-machine]')).toHaveText('1:30')
  await expect(covered.locator('[data-human]')).toHaveText('1:00')
  // Più ore macchina che ore uomo non è un'anomalia: nessun segno.
  await expect(covered.locator('.machine-flag')).toHaveCount(0)
  const uncovered = page.locator('[data-day="2019-02-04"] [data-line="MAC_ALFA"]')
  await expect(uncovered.locator('.machine-flag')).toHaveText('scoperto')
  const folder = page.locator(`[data-day="2019-02-04"] ${withPath('data-line', 'C:\\prove\\mac-ignota')}`)
  await expect(folder).toContainText('da abbinare')
  await expect(page.locator('[data-unmatched]')).toBeVisible()
  expect(await scrollsSideways(page)).toBe(false)

  await page.getByText('Solo giorni scoperti').click()
  await expect(page.locator('[data-day="2019-02-03"]')).toHaveCount(0)
  await expect(uncovered).toBeVisible()
  await expect(folder).toHaveCount(0)
  await expect(page.locator('[data-total="MAC_ALFA"] [data-machine]')).toHaveText('0:40')
  expect(errors).toEqual([])
})

test('una cartella si abbina dalla pagina «Cartelle di lavoro» e le sue ore passano al progetto', async ({ page, request }) => {
  await addProject(request, 'CLMAB', 'MAC_BETA')
  await session(request, 'mac-b1', 'D:\\lavori\\mac-beta\\app', '2019-03-03T09:00:00Z', '2019-03-03T09:45:00Z')
  const errors = await start(page)
  await openMachineHours(page, '2019-03-01', '2019-03-31')
  await expect(page.locator(withPath('data-line', 'D:\\lavori\\mac-beta\\app'))).toContainText('da abbinare')

  const unmatched = page.locator(withPath('data-unmatched-folder', 'D:\\lavori\\mac-beta\\app'))
  const link = page.locator(withPath('data-link', 'D:\\lavori\\mac-beta'))
  await page.getByRole('button', { name: 'Abbina le cartelle' }).click()
  await expect(page.getByRole('heading', { name: 'Cartelle di lavoro', exact: true })).toBeVisible()
  await unmatched.getByRole('button', { name: 'Abbina…' }).click()
  // La cartella si accorcia a quella che la contiene: l'abbinamento vale anche per le sottocartelle.
  await page.locator('#folder-path').fill('D:\\lavori\\mac-beta')
  await page.locator('#folder-project').click()
  await page.getByRole('option', { name: 'MAC_BETA', exact: true }).click()
  await page.getByRole('button', { name: 'Abbina', exact: true }).click()
  await expect(page.getByRole('dialog')).toHaveCount(0)
  await expect(link).toContainText('MAC_BETA · CLMAB')
  await expect(unmatched).toHaveCount(0)

  await openMachineHours(page, '2019-03-01', '2019-03-31')
  const line = page.locator('[data-day="2019-03-03"] [data-line="MAC_BETA"]')
  await expect(line.locator('[data-machine]')).toHaveText('0:45')
  await expect(line.locator('.machine-flag')).toHaveText('scoperto')

  // Tolto l'ultimo progetto dalla sua etichetta, con la conferma, la cartella torna da abbinare.
  await page.getByRole('menuitem', { name: 'Cartelle di lavoro', exact: true }).click()
  await link.getByRole('button', { name: 'Togli MAC_BETA' }).click()
  await expect(link).toContainText('Premi di nuovo per togliere l\'ultimo progetto')
  await link.getByRole('button', { name: 'Conferma: togli MAC_BETA' }).click()
  await expect(link).toHaveCount(0)
  await expect(unmatched).toBeVisible()
  expect(errors).toEqual([])
})

test('una cartella con due progetti fa una riga di gruppo coperta dalle ore di uno dei due, e i progetti personali non sono mai scoperti', async ({ page, request }) => {
  const owner = await post<{ id: number }>(request, '/api/clients', { name: 'CLMAZ' })
  const zeta = (await post<{ id: number }>(request, '/api/projects', { name: 'MAC_ZETA', clientId: owner.id })).id
  const extra = (await post<{ id: number }>(request, '/api/projects', { name: 'MAC_ZETA_EXTRA', clientId: owner.id })).id
  const home = await post<{ id: number }>(request, '/api/clients', { name: 'CLMAP', personal: true })
  const eta = (await post<{ id: number }>(request, '/api/projects', { name: 'MAC_ETA', clientId: home.id })).id
  await post(request, '/api/machine-hours/folders', { folder: 'C:\\prove\\mac-zeta', projectId: zeta })
  await post(request, '/api/machine-hours/folders', { folder: 'C:\\prove\\mac-eta', projectId: eta })
  // 7 luglio: 1:00 di Claude sulla cartella, 1:00 di ore uomo sul solo secondo progetto. 8 luglio: 0:30 e nessuna ora uomo; 1:00 sul progetto personale.
  await session(request, 'mac-z1', 'C:\\prove\\mac-zeta', '2019-07-07T08:00:00Z', '2019-07-07T09:00:00Z')
  await session(request, 'mac-z2', 'C:\\prove\\mac-zeta', '2019-07-08T08:00:00Z', '2019-07-08T08:30:00Z')
  await session(request, 'mac-p1', 'C:\\prove\\mac-eta', '2019-07-08T10:00:00Z', '2019-07-08T11:00:00Z')
  await post(request, '/api/entries', { description: 'manuale', projectId: extra, start: '2019-07-07T14:00', end: '2019-07-07T15:00' })
  const errors = await start(page)

  // Il secondo progetto si aggiunge alla cartella dalla pagina «Cartelle di lavoro»; il progetto già abbinato non si propone.
  await page.getByRole('menuitem', { name: 'Cartelle di lavoro', exact: true }).click()
  const link = page.locator(withPath('data-link', 'C:\\prove\\mac-zeta'))
  await link.getByRole('button', { name: 'Aggiungi progetto' }).click()
  await expect(page.getByRole('dialog')).toContainText('Già abbinata a MAC_ZETA')
  await page.locator('#folder-project').click()
  await expect(page.getByRole('option', { name: 'MAC_ZETA', exact: true })).toHaveCount(0)
  await page.getByRole('option', { name: 'MAC_ZETA_EXTRA', exact: true }).click()
  await page.getByRole('button', { name: 'Aggiungi', exact: true }).click()
  await expect(page.getByRole('dialog')).toHaveCount(0)
  await expect(link.locator('[data-project]')).toHaveCount(2)
  await expect(link.locator('[data-project="MAC_ZETA_EXTRA"]')).toContainText('MAC_ZETA_EXTRA · CLMAZ')

  await openMachineHours(page, '2019-07-01', '2019-07-31')
  const group = page.locator('[data-day="2019-07-07"] [data-line="MAC_ZETA + MAC_ZETA_EXTRA"]')
  await expect(group.locator('[data-machine]')).toHaveText('1:00')
  await expect(group.locator('[data-human]')).toHaveText('1:00')
  await expect(group.locator('.machine-flag')).toHaveCount(0)
  await expect(page.locator('[data-day="2019-07-07"] [data-line="MAC_ZETA_EXTRA"]')).toHaveCount(0)
  await expect(page.locator('[data-day="2019-07-08"] [data-line="MAC_ZETA + MAC_ZETA_EXTRA"] .machine-flag')).toHaveText('scoperto')
  await expect(page.locator('[data-total="MAC_ZETA + MAC_ZETA_EXTRA"] [data-uncovered-days]')).toHaveText('1')
  const personal = page.locator('[data-day="2019-07-08"] [data-line="MAC_ETA"]')
  await expect(personal.locator('[data-machine]')).toHaveText('1:00')
  await expect(personal.locator('.machine-flag')).toHaveCount(0)
  await expect(page.locator('[data-total="MAC_ETA"] [data-uncovered-days]')).toHaveText('—')

  // Le sessioni della riga di gruppo; luglio è ora legale: le 08:00 UTC sono le 10:00 a Roma.
  await group.getByRole('button', { name: 'MAC_ZETA + MAC_ZETA_EXTRA · CLMAZ' }).click()
  const dialog = page.getByRole('dialog')
  await expect(dialog.locator('[data-session="mac-z1"]')).toContainText('10:00–11:00')
  await expect(dialog.locator('[data-session]')).toHaveCount(1)
  await dialog.locator('.p-dialog-footer').getByRole('button', { name: 'Chiudi' }).click()
  await expect(dialog).toHaveCount(0)

  // Tolto il secondo progetto, la cartella torna al primo e le ore uomo del secondo stanno nella sua riga.
  await page.getByRole('menuitem', { name: 'Cartelle di lavoro', exact: true }).click()
  await link.getByRole('button', { name: 'Togli MAC_ZETA_EXTRA' }).click()
  await expect(link).toContainText('Premi di nuovo per togliere il progetto')
  await link.getByRole('button', { name: 'Conferma: togli MAC_ZETA_EXTRA' }).click()
  await expect(link.locator('[data-project]')).toHaveCount(1)
  await openMachineHours(page, '2019-07-01', '2019-07-31')
  await expect(page.locator('[data-day="2019-07-07"] [data-line="MAC_ZETA"] .machine-flag')).toHaveText('scoperto')
  await expect(page.locator('[data-day="2019-07-07"] [data-line="MAC_ZETA_EXTRA"] [data-human]')).toHaveText('1:00')
  expect(errors).toEqual([])
})

test('la finestra delle sessioni mostra orari e ramo e cancella una sessione con la conferma', async ({ page, request }) => {
  const projectId = await addProject(request, 'CLMAG', 'MAC_GAMMA')
  await post(request, '/api/machine-hours/folders', { folder: 'C:\\prove\\mac-gamma', projectId })
  await session(request, 'mac-g1', 'C:\\prove\\mac-gamma', '2019-04-07T08:00:00Z', '2019-04-07T09:30:00Z', 'feat/prova')
  await session(request, 'mac-g2', 'C:\\prove\\mac-gamma', '2019-04-07T12:00:00Z', '2019-04-07T12:30:00Z')
  const errors = await start(page)
  await openMachineHours(page, '2019-04-01', '2019-04-30')
  const line = page.locator('[data-day="2019-04-07"] [data-line="MAC_GAMMA"]')
  await expect(line.locator('[data-machine]')).toHaveText('2:00')

  await line.getByRole('button', { name: 'MAC_GAMMA · CLMAG' }).click()
  const dialog = page.getByRole('dialog')
  // Aprile è ora legale: le 08:00 UTC sono le 10:00 a Roma.
  await expect(dialog.locator('[data-session="mac-g1"]')).toContainText('10:00–11:30')
  await expect(dialog.locator('[data-session="mac-g1"]')).toContainText('feat/prova')
  await expect(dialog).toContainText('il giro successivo dello script la registra di nuovo')

  await dialog.locator('[data-session="mac-g1"]').getByRole('button', { name: 'Cancella' }).click()
  await dialog.locator('[data-session="mac-g1"]').getByRole('button', { name: 'Conferma: cancella' }).click()
  await expect(dialog.locator('[data-session="mac-g1"]')).toHaveCount(0)
  await expect(line.locator('[data-machine]')).toHaveText('0:30')
  const remaining = await (await request.get('/api/machine-hours/sessions?from=2019-04-07&to=2019-04-07')).json() as { sessionId: string }[]
  expect(remaining.map((item) => item.sessionId)).toEqual(['mac-g2'])
  expect(errors).toEqual([])
})

test('il confronto si aggiorna da solo quando lo script registra o cambia un abbinamento', async ({ page, request }) => {
  const projectId = await addProject(request, 'CLMAD', 'MAC_DELTA')
  const errors = await start(page)
  await openMachineHours(page, '2019-05-01', '2019-05-31')
  await expect(page.locator('.billing-empty')).toContainText('Nessuna ora macchina')
  await page.evaluate(() => { (window as unknown as { sameDocument: boolean }).sameDocument = true })

  await session(request, 'mac-d1', 'C:\\prove\\mac-delta', '2019-05-05T09:00:00Z', '2019-05-05T10:00:00Z')
  await expect(page.locator(withPath('data-line', 'C:\\prove\\mac-delta'))).toContainText('da abbinare')
  await post(request, '/api/machine-hours/folders', { folder: 'C:\\prove\\mac-delta', projectId })
  await expect(page.locator('[data-day="2019-05-05"] [data-line="MAC_DELTA"] [data-machine]')).toHaveText('1:00')
  expect(await page.evaluate(() => (window as unknown as { sameDocument?: boolean }).sameDocument)).toBe(true)
  expect(errors).toEqual([])
})

test('le cartelle temporanee tengono le ore, non si abbinano e usate in più giorni sono un\'anomalia', async ({ page, request }) => {
  const scratchpad = 'C:\\Users\\prova\\AppData\\Local\\Temp\\claude\\mac-theta\\scratchpad'
  const desktop = 'C:\\Users\\prova\\AppData\\Roaming\\Claude\\scratch-workspaces\\mac-theta\\scratch-2019-08-03'
  const projectId = await addProject(request, 'CLMAT', 'MAC_THETA')
  await session(request, 'mac-t1', scratchpad, '2019-08-03T09:00:00Z', '2019-08-03T09:10:00Z')
  await session(request, 'mac-t2', desktop, '2019-08-03T10:00:00Z', '2019-08-03T11:00:00Z', 'main', 'mac-theta.example')
  await session(request, 'mac-t3', desktop, '2019-08-05T10:00:00Z', '2019-08-05T10:30:00Z', 'main', 'mac-theta: contatti')
  const refused = await request.post('/api/machine-hours/folders', { data: { folder: desktop, projectId } })
  expect(refused.ok()).toBe(false)
  expect(await refused.text()).toContain('cartella temporanea')
  const errors = await start(page)
  await openMachineHours(page, '2019-08-01', '2019-08-31')

  await expect(page.locator(`[data-day="2019-08-03"] ${withPath('data-line', scratchpad)}`)).toContainText('temporanea')
  await expect(page.locator(`[data-day="2019-08-05"] ${withPath('data-line', desktop)} [data-machine]`)).toHaveText('0:30')
  await expect(page.locator('[data-anomaly]')).toContainText('in più giorni')
  await page.getByRole('button', { name: 'Vedi le cartelle' }).click()

  // La sezione delle temporanee si apre da sola per l'anomalia; le temporanee non stanno fra le cartelle da abbinare.
  await expect(page.locator('[data-temporary-section]')).toHaveAttribute('open', '')
  await expect(page.locator(withPath('data-temporary-folder', desktop))).toContainText('in più giorni')
  await expect(page.locator(withPath('data-temporary-folder', scratchpad)).locator('.machine-flag')).toHaveCount(0)
  await expect(page.locator(withPath('data-unmatched-folder', desktop))).toHaveCount(0)
  await expect(page.locator('[data-temporary-section]').getByRole('button', { name: 'Abbina…' })).toHaveCount(0)
  // Sotto la cartella, i titoli delle sue sessioni dalla più recente.
  await expect(page.locator(withPath('data-temporary-folder', desktop)).locator('[data-title]')).toHaveText(['Sessione: mac-theta: contatti', 'Sessione: mac-theta.example'])
  expect(await scrollsSideways(page)).toBe(false)

  // Ignorata dall'MCP o dall'API, la cartella resta con il segno «ignorata» e non è più un'anomalia; ripristinata, torna.
  const desktopRow = page.locator(withPath('data-temporary-folder', desktop))
  await send(request, 'POST', '/api/machine-hours/dismissed-folders', { folder: desktop })
  await expect(desktopRow.locator('[data-dismissed]')).toHaveText('ignorata')
  await expect(desktopRow.locator('.machine-flag')).toHaveCount(0)
  await send(request, 'DELETE', '/api/machine-hours/dismissed-folders', { folder: desktop })
  await expect(desktopRow.locator('.machine-flag')).toHaveText('in più giorni')
  await expect(desktopRow.locator('[data-dismissed]')).toHaveCount(0)
  expect(errors).toEqual([])
})

test('un giorno scoperto ignorato resta nel confronto con il segno «ignorato» e non conta fra i giorni scoperti', async ({ page, request }) => {
  const projectId = await addProject(request, 'CLMAI', 'MAC_IOTA')
  await post(request, '/api/machine-hours/folders', { folder: 'C:\\prove\\mac-iota', projectId })
  await session(request, 'mac-i1', 'C:\\prove\\mac-iota', '2019-09-03T09:00:00Z', '2019-09-03T10:00:00Z')
  await session(request, 'mac-i2', 'C:\\prove\\mac-iota', '2019-09-04T09:00:00Z', '2019-09-04T10:00:00Z')
  const errors = await start(page)
  await openMachineHours(page, '2019-09-01', '2019-09-30')
  await expect(page.locator('[data-total="MAC_IOTA"] [data-uncovered-days]')).toHaveText('2')

  await send(request, 'POST', '/api/machine-hours/dismissed-days', { date: '2019-09-03', projectIds: [projectId] })
  const dismissed = page.locator('[data-day="2019-09-03"] [data-line="MAC_IOTA"]')
  await expect(dismissed.locator('[data-dismissed]')).toHaveText('ignorato')
  await expect(dismissed.locator('.machine-flag')).toHaveCount(0)
  await expect(page.locator('[data-total="MAC_IOTA"] [data-uncovered-days]')).toHaveText('1')
  await expect(page.locator('[data-day="2019-09-04"] [data-line="MAC_IOTA"] .machine-flag')).toHaveText('scoperto')

  // Il filtro per cartella dell'API lascia solo le righe del progetto della cartella, con il segno.
  const filtered = await (await request.get('/api/machine-hours/comparison?from=2019-09-01&to=2019-09-30&folder=' + encodeURIComponent('C:\\prove\\mac-iota\\web'))).json() as { lines: { date: string; dismissed: boolean; uncovered: boolean }[] }
  expect(filtered.lines.map((line) => [line.date, line.dismissed, line.uncovered])).toEqual([['2019-09-03', true, false], ['2019-09-04', false, true]])

  await send(request, 'DELETE', '/api/machine-hours/dismissed-days', { date: '2019-09-03', projectIds: [projectId] })
  await expect(page.locator('[data-total="MAC_IOTA"] [data-uncovered-days]')).toHaveText('2')
  await expect(dismissed.locator('[data-dismissed]')).toHaveCount(0)
  expect(errors).toEqual([])
})

test('a 400 px le due pagine sono schede senza scorrimento di lato', async ({ page, request }) => {
  const projectId = await addProject(request, 'CLMAE', 'MAC_EPSILON')
  await post(request, '/api/machine-hours/folders', { folder: 'C:\\prove\\mac-epsilon', projectId })
  await session(request, 'mac-e1', 'C:\\prove\\mac-epsilon', '2019-06-02T09:00:00Z', '2019-06-02T10:00:00Z')
  await session(request, 'mac-e2', 'C:\\Users\\qualcuno\\una\\cartella\\di\\lavoro\\molto\\lunga\\senza\\abbinamento', '2019-06-02T11:00:00Z', '2019-06-02T11:30:00Z')
  await page.setViewportSize({ width: 400, height: 800 })
  const errors = await start(page)
  await page.getByRole('button', { name: 'Menu', exact: true }).click()
  await openMachineHours(page, '2019-06-01', '2019-06-30')
  await expect(page.locator('[data-day="2019-06-02"] [data-line="MAC_EPSILON"]')).toBeVisible()
  // Le intestazioni delle colonne spariscono: ogni valore porta la sua etichetta.
  await expect(page.locator('.stack-table thead').first()).toBeHidden()
  expect(await scrollsSideways(page)).toBe(false)

  await page.getByRole('button', { name: 'Menu', exact: true }).click()
  await page.getByRole('menuitem', { name: 'Cartelle di lavoro', exact: true }).click()
  await expect(page.getByRole('heading', { name: 'Cartelle di lavoro', exact: true })).toBeVisible()
  await expect(page.locator(withPath('data-link', 'C:\\prove\\mac-epsilon'))).toBeVisible()
  expect(await scrollsSideways(page)).toBe(false)
  expect(errors).toEqual([])
})
