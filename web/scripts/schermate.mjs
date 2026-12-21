// Rifà le immagini dei README (docs/immagini in italiano, docs/immagini/en in inglese) con clienti, progetti e ore
// inventati, così nella pagina pubblica non finisce nulla di vero. Per ogni lingua avvia il servizio compilato su un database
// temporaneo e su una porta libera, lo riempie dall'API e dall'MCP con i dati inventati in quella lingua, fotografa le pagine
// e butta tutto. Da rilanciare quando cambia ciò che le immagini mostrano; in web:
//   npm run build; dotnet build ..; node scripts/schermate.mjs [it|en]
// Senza lingua le fa tutte e due. Con «--demo [it|en]» non fotografa: riempie il database e lascia il servizio acceso
// (si ferma con Ctrl+C), per provare l'MCP con un client vero sugli stessi dati inventati; l'indirizzo lo scrive a video.
// I giorni si contano da oggi, perché la pagina «Progetti» mostra sempre le ultime otto settimane: rifacendo le immagini
// cambiano le date, non la sostanza. Nei giorni festivi non ci sono voci: dopo le feste di fine anno conviene aspettare.
// Le scritte cercate nelle pagine (menu, pulsanti) si leggono dai file delle lingue, così valgono in ogni lingua.
import { chromium } from '@playwright/test'
import { spawn } from 'node:child_process'
import { mkdirSync, mkdtempSync, readFileSync, rmSync } from 'node:fs'
import { createServer } from 'node:net'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { fileURLToPath } from 'node:url'

const program = fileURLToPath(new URL('../../src/Oroclocco/bin/Debug/net10.0/Oroclocco.dll', import.meta.url))
const locales = fileURLToPath(new URL('../src/locales/', import.meta.url))

/** Testi di un'area dell'interfaccia (menu, calendar, export…) nella lingua indicata, dai file delle lingue. */
const labelsOf = (language, area) => JSON.parse(readFileSync(join(locales, language, `${area}.json`), 'utf8'))

/*
  Clienti e progetti, uguali in ogni lingua per codici, tariffe, colori e ore; i testi stanno in TEXTS. blocks sono i
  blocchi di lavoro (al più 20 fra tutti) nelle sette settimane prima della scorsa, dalla più vecchia; quelle ancora più
  vecchie ripetono la prima. machine dice se nella cartella del progetto lavora anche Claude Code.
*/
const CLIENTS = [
  { name: 'NUV', hourlyRateCents: 4500, color: '#d9668f' },
  { name: 'VIV', hourlyRateCents: 5000, color: '#4f9d69' },
  { name: 'MUS', hourlyRateCents: 5500, color: '#4a86c5' },
  { name: 'IO', personal: true, color: '#8d7bc4' },
]

const PROJECTS = [
  { name: 'NUV_ORD', client: 'NUV', contactPerson: 'Agata', phase: 'DEVELOPMENT', blocks: [6, 6, 5, 7, 6, 7, 9], machine: true },
  {
    name: 'NUV_SITO', client: 'NUV', contactPerson: 'Agata', phase: 'RELEASED', blocks: [4, 4, 3, 1, 0, 0, 0],
    billingType: 'FIXED', fixedAmountCents: 120000, fixedQuantity: 4, fixedUnit: 'DAYS',
  },
  { name: 'VIV_SERRA', client: 'VIV', contactPerson: 'Ulisse', phase: 'BETA', blocks: [4, 5, 6, 5, 7, 6, 5], machine: true },
  { name: 'VIV_CAT', client: 'VIV', contactPerson: 'Ulisse', phase: 'WAITING_CLIENT', blocks: [3, 2, 2, 1, 1, 0, 0], machine: true },
  {
    name: 'MUS_GUIDA', client: 'MUS', contactPerson: 'Olimpia', phase: 'DESIGN', blocks: [0, 1, 2, 3, 3, 4, 3],
    billingType: 'FIXED', fixedAmountCents: 240000, fixedQuantity: 8, fixedUnit: 'DAYS',
  },
  { name: 'MUS_BIGL', client: 'MUS', contactPerson: 'Olimpia', phase: 'QUOTE', blocks: [0, 0, 0, 0, 1, 1, 0] },
  { name: 'STELLE', client: 'IO', billable: false, phase: 'DEVELOPMENT', blocks: [1, 1, 2, 1, 2, 1, 2], machine: true },
  { name: 'ALBUM', client: 'IO', billable: false, phase: 'PAUSED', blocks: [1, 1, 0, 0, 0, 0, 0] },
]

/*
  Testi inventati di ogni lingua: nome completo dei clienti, e per ogni progetto nome completo, riga di stato, prossimo
  passo, descrizioni del lavoro (work, nello stesso ordine in ogni lingua: LAST_WEEK le indica per posizione) ed eventuale
  descrizione del forfait.
*/
const TEXTS = {
  it: {
    clients: { NUV: 'Pasticceria Nuvola', VIV: 'Vivaio Tre Querce', MUS: 'Museo del Bottone', IO: 'Progetti miei' },
    projects: {
      NUV_ORD: {
        fullName: 'Ordini delle torte', status: 'Il cliente sceglie torta, misura e giorno di ritiro; manca la conferma per posta.',
        next: 'Scrivere il messaggio di conferma e provarlo con tre ordini finti.',
        work: ['Scelta del giorno di ritiro', 'Misure e prezzi delle torte', 'Elenco degli ordini per il laboratorio', 'Prova con la pasticceria', 'Messaggio di conferma'],
      },
      NUV_SITO: {
        fullName: 'Sito della pasticceria', status: 'In linea, con le foto nuove.', next: 'Sentire Agata dopo le feste.',
        work: ['Foto delle torte', 'Pagina degli orari', 'Correzioni ai testi'], fixedDescription: 'Sito di cinque pagine',
      },
      VIV_SERRA: {
        fullName: 'Sensori della serra', status: 'I sei sensori mandano temperatura e umidità ogni cinque minuti.',
        next: 'Avviso quando la serra scende sotto gli 8 gradi.',
        work: ['Grafico della temperatura', 'Lettura dei sensori', 'Avviso per il freddo', 'Sopralluogo in serra'],
      },
      VIV_CAT: {
        fullName: 'Catalogo delle piante', status: 'Il catalogo è pronto per 140 piante.', next: 'Aspettiamo le foto delle rose.',
        work: ['Schede delle piante', 'Ricerca per colore del fiore'],
      },
      MUS_GUIDA: {
        fullName: 'Guida per i visitatori', status: 'Scelti i tre percorsi della visita.', next: 'Disegnare la pagina di una sala.',
        work: ['Percorsi della visita', 'Bozza delle schermate', 'Riunione al museo'], fixedDescription: 'Guida sul telefono, tre percorsi',
      },
      MUS_BIGL: {
        fullName: 'Biglietteria', status: 'Preventivo consegnato.', next: 'Risposta attesa a gennaio.',
        work: ['Stesura del preventivo', 'Conto dei biglietti', 'Riunione al museo'],
      },
      STELLE: {
        fullName: 'Mappa delle stelle', status: 'Riconosce trenta costellazioni dalla foto del cielo.', next: 'Cercare una stella per nome.',
        work: ['Riconoscere le costellazioni', 'Scheda della stella'],
      },
      ALBUM: { fullName: 'Album delle foto di famiglia', status: 'Fermo: funziona già come serve.', next: '', work: ['Foto ordinate per anno'] },
    },
    call: 'Telefonata di chiarimento',
    note: 'Portare gli stivali: il vialetto si allaga.',
  },
  en: {
    clients: { NUV: 'Cloud Pastry Shop', VIV: 'Three Oaks Nursery', MUS: 'Button Museum', IO: 'My own projects' },
    projects: {
      NUV_ORD: {
        fullName: 'Cake orders', status: 'Customers choose cake, size and pick-up day; the e-mail confirmation is missing.',
        next: 'Write the confirmation message and try it with three fake orders.',
        work: ['Choosing the pick-up day', 'Cake sizes and prices', 'Order list for the bakery', 'Test with the pastry shop', 'Confirmation message'],
      },
      NUV_SITO: {
        fullName: 'Pastry shop website', status: 'Online, with the new photos.', next: 'Call Agata after the holidays.',
        work: ['Cake photos', 'Opening hours page', 'Text corrections'], fixedDescription: 'Five-page website',
      },
      VIV_SERRA: {
        fullName: 'Greenhouse sensors', status: 'The six sensors send temperature and humidity every five minutes.',
        next: 'Alert when the greenhouse drops below 8 degrees.',
        work: ['Temperature chart', 'Reading the sensors', 'Frost alert', 'Greenhouse visit'],
      },
      VIV_CAT: {
        fullName: 'Plant catalogue', status: 'The catalogue is ready for 140 plants.', next: 'Waiting for the photos of the roses.',
        work: ['Plant cards', 'Search by flower colour'],
      },
      MUS_GUIDA: {
        fullName: 'Visitor guide', status: 'The three visit routes are chosen.', next: 'Design the page of a room.',
        work: ['Visit routes', 'Screen drafts', 'Meeting at the museum'], fixedDescription: 'Phone guide, three routes',
      },
      MUS_BIGL: {
        fullName: 'Ticket office', status: 'Quote delivered.', next: 'Answer expected in January.',
        work: ['Writing the quote', 'Ticket counts', 'Meeting at the museum'],
      },
      STELLE: {
        fullName: 'Star map', status: 'Recognises thirty constellations from a photo of the sky.', next: 'Search for a star by name.',
        work: ['Recognising constellations', 'Star card'],
      },
      ALBUM: { fullName: 'Family photo album', status: 'Paused: it already does what it should.', next: '', work: ['Photos sorted by year'] },
    },
    call: 'Clarification call',
    note: 'Bring boots: the path floods.',
  },
}

/*
  Per ogni lingua: cartella e nomi dei file delle immagini, lingua e Paese da impostare, lingua del browser. Le immagini
  italiane tengono i nomi di prima, usati dai README.
*/
const LANGUAGES = {
  it: {
    folder: '../../docs/immagini/', locale: 'it-IT',
    files: {
      calendar: 'calendario', month: 'calendario-mese', phone: 'telefono', export: 'esportazione', chart: 'grafico',
      invoices: 'fatture', diary: 'diario', overview: 'progetti', machine: 'ore-macchina', settings: 'impostazioni',
    },
  },
  en: {
    folder: '../../docs/immagini/en/', locale: 'en-GB',
    files: {
      calendar: 'calendar-week', month: 'calendar-month', phone: 'phone', export: 'export-table', chart: 'export-chart',
      invoices: 'invoices', diary: 'diary', overview: 'projects', machine: 'machine-hours', settings: 'settings',
    },
  },
}

// Orari dei quattro blocchi di una giornata, per le settimane riempite in automatico.
const SLOTS = [['08:30', '10:30'], ['10:45', '12:30'], ['14:00', '16:00'], ['16:15', '17:45']]

// La settimana scorsa, quella che si vede nel calendario: [giorno da lunedì, inizio, fine, progetto, lavoro, altro]. Il
// lavoro è la posizione nell'elenco work del progetto, oppure 'call' per la telefonata; altro.note mette la nota interna.
const LAST_WEEK = [
  [0, '08:30', '10:45', 'NUV_ORD', 0],
  [0, '11:00', '12:30', 'VIV_SERRA', 0],
  [0, '14:00', '17:00', 'NUV_ORD', 2],
  [1, '09:00', '11:00', 'MUS_GUIDA', 2],
  [1, '11:15', '12:30', 'NUV_ORD', 1],
  [1, '14:00', '16:30', 'VIV_SERRA', 1],
  [1, '16:45', '18:00', 'STELLE', 0],
  [2, '08:30', '12:00', 'VIV_SERRA', 3, { note: true }],
  [2, '14:00', '15:30', 'MUS_GUIDA', 1],
  [2, '15:45', '17:45', 'NUV_ORD', 3],
  [3, '08:30', '10:00', 'VIV_SERRA', 2],
  [3, '10:15', '12:30', 'NUV_ORD', 4],
  [3, '14:00', '15:00', 'NUV_ORD', 'call', { billable: false }],
  [3, '15:15', '17:45', 'MUS_GUIDA', 1],
  [4, '09:00', '12:00', 'NUV_ORD', 4],
  [4, '14:00', '15:30', 'VIV_SERRA', 0],
  [4, '15:45', '18:00', 'STELLE', 1],
]

const addDays = (day, days) => new Date(Date.parse(`${day}T00:00:00Z`) + days * 86_400_000).toISOString().slice(0, 10)
const today = new Date().toLocaleDateString('sv-SE', { timeZone: 'Europe/Rome' })
const monday = addDays(today, -((new Date(`${today}T00:00:00Z`).getUTCDay() + 6) % 7))
const thisMonth = `${today.slice(0, 7)}-01`
const lastMonthEnd = addDays(thisMonth, -1)
const lastMonth = `${lastMonthEnd.slice(0, 7)}-01`
const folderOf = (name) => `C:\\progetti\\${name.toLowerCase().replace('_', '-')}`

const freePort = () => new Promise((resolve, reject) => {
  const probe = createServer()
  probe.on('error', reject)
  probe.listen(0, '127.0.0.1', () => {
    const { port } = probe.address()
    probe.close(() => resolve(port))
  })
})

/**
 * Avvia il servizio compilato su un database nuovo in una cartella temporanea e aspetta che risponda. Restituisce
 * l'indirizzo e la funzione che lo ferma e cancella la cartella.
 */
async function startService() {
  const bench = mkdtempSync(join(tmpdir(), 'oroclocco-schermate-'))
  const address = `http://127.0.0.1:${await freePort()}`
  const service = spawn('dotnet', [program, '--urls', address], { cwd: bench, env: { ...process.env, OROCLOCCO_DB: join(bench, 'prova.db') }, stdio: 'ignore' })
  const stop = async () => {
    if (service.exitCode === null) {
      const closed = new Promise((resolve) => service.once('exit', resolve))
      service.kill()
      await closed
    }
    rmSync(bench, { recursive: true, force: true, maxRetries: 5, retryDelay: 200 })
  }
  try {
    for (let attempt = 0; ; attempt++) {
      try { if ((await fetch(`${address}/api/clients`)).ok) break } catch { if (attempt > 40) throw new Error('Il servizio non si avvia: manca «dotnet build»?') }
      await new Promise((resolve) => setTimeout(resolve, 500))
    }
  } catch (error) {
    await stop()
    throw error
  }
  return { address, stop }
}

/**
 * Riempie il database del servizio con clienti, progetti, voci, ore macchina e fatture inventati, nella lingua indicata. Un
 * database nuovo parte in inglese e senza Paese: qui si imposta la lingua delle immagini, con le festività italiane.
 */
async function fill(address, language) {
  const texts = TEXTS[language]
  const post = async (path, body) => {
    const response = await fetch(address + path, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) })
    if (!response.ok) throw new Error(`${path}: ${await response.text()}`)
    return response.json()
  }
  /** Chiama uno strumento MCP, come farebbe Claude Code, e ne restituisce il risultato. */
  const mcp = async (name, args) => {
    const response = await fetch(`${address}/mcp`, {
      method: 'POST',
      headers: { Accept: 'application/json, text/event-stream', 'Content-Type': 'application/json' },
      body: JSON.stringify({ jsonrpc: '2.0', id: 1, method: 'tools/call', params: { name, arguments: args } }),
    })
    const text = await response.text()
    const payload = JSON.parse(text.split('\n').find((line) => line.startsWith('data: '))?.slice(6) ?? text)
    if (!payload.result || payload.result.isError) throw new Error(`${name}: ${text}`)
    return JSON.parse(payload.result.content[0].text)
  }

  const settings = await fetch(`${address}/api/settings`, {
    method: 'PATCH', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ language, country: 'IT' }),
  })
  if (!settings.ok) throw new Error(`/api/settings: ${await settings.text()}`)
  const clientIds = {}
  for (const client of CLIENTS) clientIds[client.name] = (await post('/api/clients', { ...client, fullName: texts.clients[client.name] })).id
  const projectIds = {}
  for (const { client, blocks, machine, ...project } of PROJECTS) {
    const { fullName, fixedDescription } = texts.projects[project.name]
    const body = { billable: true, ...project, fullName, ...(fixedDescription ? { fixedDescription } : {}), clientId: clientIds[client] }
    projectIds[project.name] = (await post('/api/projects', body)).id
    if (machine) await post('/api/machine-hours/folders', { folder: folderOf(project.name), projectId: projectIds[project.name] })
  }

  const holidays = new Set((await (await fetch(`${address}/api/holidays?from=${addDays(monday, -98)}&to=${today}`)).json()).map((holiday) => holiday.date))
  const sessions = []
  const addEntry = async (day, start, end, name, description, extra = {}) => {
    if (holidays.has(day) || day >= today) return
    const project = PROJECTS.find((item) => item.name === name)
    await post('/api/entries', { description, projectId: projectIds[name], billable: project.billable !== false, start: `${day}T${start}`, end: `${day}T${end}`, ...extra })
    if (project.machine) sessions.push([day, start, end, folderOf(name)])
  }
  const lastWeekEntry = (day, [start, end, name, work, { note, ...extra } = {}]) => addEntry(
    day, start, end, name, work === 'call' ? texts.call : texts.projects[name].work[work], note ? { ...extra, internalNote: texts.note } : extra)

  // Le settimane più vecchie: i blocchi di ogni progetto si alternano nei giorni, senza sovrapporsi.
  for (let back = 13; back >= 2; back--) {
    const week = addDays(monday, -7 * back)
    const queue = []
    const left = PROJECTS.map((project) => ({ project, blocks: project.blocks[Math.max(0, 8 - back)] }))
    while (left.some((item) => item.blocks > 0)) for (const item of left) if (item.blocks-- > 0) queue.push(item.project)
    for (const [index, project] of queue.slice(0, 20).entries()) {
      const [start, end] = SLOTS[index % 4]
      const work = texts.projects[project.name].work
      await addEntry(addDays(week, Math.floor(index / 4)), start, end, project.name, work[(index + back) % work.length])
    }
  }
  for (const [shift, ...entry] of LAST_WEEK) await lastWeekEntry(addDays(monday, shift - 7), entry)
  // La settimana in corso ripete l'inizio di quella scorsa, fino a ieri.
  for (const [shift, ...entry] of LAST_WEEK) await lastWeekEntry(addDays(monday, shift), entry)

  // Claude Code lavora mentre lavora l'utente, un po' meno a lungo; più un giorno in cui ha lavorato da solo («scoperto»).
  const utc = (day, time, minutes = 0) => {
    const guess = new Date(`${day}T${time}:00Z`)
    const shown = guess.toLocaleString('sv-SE', { timeZone: 'Europe/Rome' }).replace(' ', 'T')
    return new Date(guess.getTime() - (Date.parse(`${shown}Z`) - guess.getTime()) + minutes * 60_000).toISOString()
  }
  const drafts = sessions.map(([day, start, end, folder], index) => ({
    sessionId: `finta-${index}`, folder, gitBranch: 'main', scriptVersion: '3', title: '',
    intervals: [{ start: utc(day, start, 10), end: utc(day, end, -15 * (1 + (index % 3))) }],
  }))
  const alone = [2, 3, 4].map((shift) => addDays(monday, shift - 7)).find((day) => !holidays.has(day))
  drafts.push({ sessionId: 'finta-sola', folder: folderOf('VIV_CAT'), gitBranch: 'main', scriptVersion: '3', title: '', intervals: [{ start: utc(alone, '12:40'), end: utc(alone, '13:50') }] })
  await post('/api/machine-hours/sessions', { sessions: drafts })

  for (const project of PROJECTS) {
    const { status, next } = texts.projects[project.name]
    await mcp('record_project_status', { projectId: projectIds[project.name], statusText: status, nextStep: next })
  }

  // Fatturato tutto fino a due mesi fa e, del mese scorso, il solo vivaio.
  const invoice = (name, to, reference) => mcp('mark_invoiced', { projectId: projectIds[name], from: addDays(monday, -98), to, invoicedOn: to, invoiceReference: reference, confirm: true })
  await invoice('NUV_ORD', addDays(lastMonth, -1), '31')
  await invoice('VIV_SERRA', addDays(lastMonth, -1), '32')
  await invoice('VIV_CAT', addDays(lastMonth, -1), '32')
  await invoice('VIV_SERRA', lastMonthEnd, '35')
  await invoice('VIV_CAT', lastMonthEnd, '35')
}

/** Fotografa le pagine di una lingua: servizio nuovo, dati inventati in quella lingua, immagini nella sua cartella. */
async function shootLanguage(language) {
  const { folder, locale, files } = LANGUAGES[language]
  const images = fileURLToPath(new URL(folder, import.meta.url))
  const menu = labelsOf(language, 'menu')
  const calendarLabels = labelsOf(language, 'calendar')
  const exportLabels = labelsOf(language, 'export')
  const { address, stop } = await startService()
  let browser
  try {
    await fill(address, language)
    mkdirSync(images, { recursive: true })
    browser = await chromium.launch()

    /** Apre una pagina dell'applicazione (chiave di menu.pages), con il menu laterale aperto o chiuso. */
    const open = async (key, { width = 1280, height = 800, withMenu = false, mobile = false } = {}) => {
      const page = await browser.newPage({ viewport: { width, height }, deviceScaleFactor: mobile ? 2 : 1.5, locale, timezoneId: 'Europe/Rome', hasTouch: mobile })
      await page.addInitScript((value) => localStorage.setItem('oroclocco.menu-aperto', value), String(withMenu || key !== 'calendar'))
      await page.goto(address)
      if (key !== 'calendar') {
        await page.getByRole('menuitem', { name: menu.pages[key], exact: true }).click()
        if (!withMenu) await page.getByRole('button', { name: menu.label, exact: true }).first().click()
      }
      await page.waitForTimeout(1200)
      return page
    }
    /** Fotografa la finestra, oppure il solo elemento indicato. */
    const shoot = async (page, key, element = page) => {
      await page.mouse.move(0, 0)
      await page.waitForTimeout(500)
      await element.screenshot({ path: join(images, `${files[key]}.png`) })
      console.log(`scritta ${language}/${files[key]}.png`)
    }

    const calendar = await open('calendar', { withMenu: true, height: 860 })
    await calendar.getByRole('button', { name: calendarLabels.previous }).click()
    await shoot(calendar, 'calendar')

    const month = await open('calendar', { height: 860 })
    await month.getByRole('button', { name: calendarLabels.viewMonth, exact: true }).first().click()
    await month.waitForTimeout(800)
    await shoot(month, 'month')

    const overview = await open('overview', { height: 760 })
    await overview.locator('[data-overview-project="NUV_ORD"]').click()
    await shoot(overview, 'overview')

    const exporting = await open('export', { height: 830 })
    await exporting.locator('[data-project="MUS_BIGL"] .billing-toggle').click()
    await shoot(exporting, 'export')
    await exporting.locator(`[aria-label="${exportLabels.status}"]`).getByRole('button', { name: exportLabels.invoiced.all }).click()
    await exporting.locator('[data-export-views]').getByRole('button', { name: exportLabels.viewChart }).click()
    await shoot(exporting, 'chart', exporting.locator('[data-export-chart]'))

    const invoices = await open('invoices', { height: 330 })
    await shoot(invoices, 'invoices')

    const diary = await open('diary', { height: 860 })
    await diary.locator('#diary-project').click()
    await diary.getByRole('option', { name: /^NUV_ORD/ }).click()
    await diary.waitForTimeout(800)
    await shoot(diary, 'diary')

    const machine = await open('machine', { height: 860 })
    await shoot(machine, 'machine')

    const settings = await open('settings', { width: 900, height: 660 })
    await shoot(settings, 'settings')

    // Sul telefono il calendario si apre su oggi: si torna all'ultimo giorno con delle ore.
    const phone = await open('calendar', { width: 390, height: 760, mobile: true })
    for (let back = 0; back < 10 && await phone.locator('[data-entry]').count() === 0; back++) {
      await phone.getByRole('button', { name: calendarLabels.previous }).click()
      await phone.waitForTimeout(600)
    }
    await shoot(phone, 'phone')
  } finally {
    await browser?.close()
    await stop()
  }
}

const args = process.argv.slice(2)
if (args[0] === '--demo') {
  const language = args[1] ?? 'en'
  const { address, stop } = await startService()
  await fill(address, language)
  console.log(`Servizio di prova con i dati inventati (${language}) su ${address}, MCP su ${address}/mcp. Ctrl+C per fermarlo.`)
  process.once('SIGINT', async () => {
    await stop()
    process.exit(0)
  })
} else {
  for (const language of args.length > 0 ? args : Object.keys(LANGUAGES)) await shootLanguage(language)
}
