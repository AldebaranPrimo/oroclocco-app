// Accesso all'API del servizio: tipi dei dati e gestione uniforme degli errori. I valori dei parametri inviati al servizio
// sono in inglese, qualunque sia la lingua dell'interfaccia (regola del progetto: ciò che l'utente può vedere,
// anche via MCP o API, è in inglese); i testi mostrati, compresi i messaggi d'errore di riserva, vengono da i18n.ts.
import { i18n } from './i18n'

export interface TagReference { id: number; name: string }

/**
 * Voce di tempo; clientPersonal è vero se il cliente del suo progetto è segnato «Cliente personale». internalNote è la nota
 * interna, solo per l'utente: il servizio non la mette mai nelle esportazioni ('' se non c'è).
 */
export interface Entry {
  id: number
  description: string
  internalNote: string
  start: string
  end: string | null
  running: boolean
  durationSeconds: number
  projectId: number | null
  projectName: string | null
  clientName: string | null
  clientPersonal: boolean
  taskId: number | null
  taskName: string | null
  tags: TagReference[]
  billable: boolean
  /** Fatturabile a ore: fatturabile e di un progetto non a forfait; lo calcola il servizio. */
  hourlyBillable: boolean
  invoicedOn: string | null
  invoiceReference: string | null
}

/**
 * Cliente: name è la sigla, fullName la denominazione completa ('' se non indicata); hourlyRateCents è la tariffa oraria
 * in centesimi, ereditata dai progetti che non ne hanno una propria (null se non indicata). personal segna il cliente
 * che raccoglie i progetti personali: le loro voci nuove nascono non fatturabili. color è il colore scelto ('#RRGGBB',
 * '' se non scelto), effectiveColor quello che vale, il scelto o uno automatico: è la banda delle voci nel calendario e
 * la base delle sfumature dei suoi progetti.
 */
export interface Client {
  id: number
  name: string
  fullName: string
  archived: boolean
  note: string
  email: string
  address: string
  hourlyRateCents: number | null
  personal: boolean
  color: string
  effectiveColor: string
}

/** Come si fattura un progetto: a ore, con la tariffa oraria, o a forfait, con un importo fisso. */
export type BillingType = 'HOURLY' | 'FIXED'

/** Unità della quantità di un forfait: giornate o ore. */
export type FixedUnit = 'DAYS' | 'HOURS'

/**
 * Fase dell'avanzamento di un progetto: undici codici, salvati in inglese; le etichette italiane stanno in overview.ts.
 * Un progetto senza fase (null) è «Fase da assegnare».
 */
export type ProjectPhase =
  | 'IDEA' | 'ANALYSIS' | 'QUOTE' | 'DESIGN' | 'DEVELOPMENT' | 'BETA' | 'RELEASED' | 'EVOLUTION' | 'WAITING_CLIENT' | 'PAUSED' | 'CLOSED'

/**
 * Progetto. hourlyRateCents è la tariffa propria (null: eredita quella del cliente), effectiveHourlyRateCents quella che
 * vale, clientHourlyRateCents quella del cliente; i campi fixed* descrivono il forfait. Importi e tariffe in centesimi.
 * clientPersonal è vero se il cliente è segnato «Cliente personale». color è il colore proprio ('' se il progetto usa
 * la sfumatura del cliente), effectiveColor quello che vale, il proprio o la sfumatura; clientColor è il colore che vale
 * per il cliente, grigio se il progetto non ne ha uno. Tutti i colori nella forma '#RRGGBB'. phase è la fase (null = «Fase
 * da assegnare»); statusText e nextStep l'ultima riga di stato e il prossimo passo, scritti dalle sessioni di lavoro,
 * statusUpdatedAt l'istante in UTC in cui il servizio li ha scritti (null se mai).
 */
export interface Project {
  id: number
  name: string
  fullName: string
  clientId: number | null
  clientName: string | null
  clientPersonal: boolean
  contactPerson: string
  color: string
  effectiveColor: string
  clientColor: string
  note: string
  billable: boolean
  archived: boolean
  hourlyRateCents: number | null
  effectiveHourlyRateCents: number | null
  clientHourlyRateCents: number | null
  billingType: BillingType
  fixedAmountCents: number | null
  fixedQuantity: number | null
  fixedUnit: FixedUnit
  fixedDescription: string
  phase: ProjectPhase | null
  statusText: string
  nextStep: string
  statusUpdatedAt: string | null
}

/** Campi inviati per creare o modificare un cliente; removeHourlyRate svuota la tariffa, color '' torna al colore automatico. */
export interface ClientBody {
  name?: string
  fullName?: string
  note?: string
  email?: string
  address?: string
  hourlyRateCents?: number | null
  removeHourlyRate?: boolean
  personal?: boolean
  color?: string
}

/**
 * Campi inviati per creare o modificare un progetto; i «remove» svuotano cliente, tariffa propria (il progetto torna a
 * ereditare quella del cliente) e quantità del forfait. Un forfait richiede fixedAmountCents maggiore di zero.
 * color è il colore proprio: '' lo toglie e il progetto torna alla sfumatura del cliente; assente lo lascia com'è.
 * phase cambia la fase, removePhase la toglie («Fase da assegnare»). Un cambio di cliente di un progetto con voci
 * fatturate è rifiutato dal servizio, con un messaggio: se ne deriva uno nuovo (deriveProject).
 */
export interface ProjectBody {
  name?: string
  fullName?: string
  clientId?: number | null
  removeClient?: boolean
  contactPerson?: string
  color?: string
  note?: string
  billable?: boolean
  hourlyRateCents?: number | null
  removeHourlyRate?: boolean
  billingType?: BillingType
  fixedAmountCents?: number | null
  fixedQuantity?: number | null
  removeFixedQuantity?: boolean
  fixedUnit?: FixedUnit
  fixedDescription?: string
  phase?: ProjectPhase
  removePhase?: boolean
}

/**
 * Esito della derivazione di un progetto: old è il progetto di partenza, ora in fase «Chiuso» con le sue voci, new il
 * progetto nuovo sotto il cliente scelto, aggiunto alle cartelle di lavoro del vecchio.
 */
export interface ProjectDerivation { old: Project; new: Project }

/** Classe del filtro per fatturazione: a ore (fatturabile e HOURLY), a forfait (fatturabile e FIXED), non fatturabile. */
export type BillingClass = 'HOURLY' | 'FIXED' | 'NOT_BILLABLE'

/** Ultima attività di un progetto: il giorno (AAAA-MM-GG) e la fonte, le voci (ENTRIES) o le ore macchina (MACHINE). */
export interface ProjectActivity { date: string; source: 'ENTRIES' | 'MACHINE' }

/** Riferimento breve a un progetto: id e codice. */
export interface ProjectReference { id: number; name: string }

/**
 * Un progetto nella panoramica della pagina «Progetti», calcolata dal servizio. name è il codice, fullName la denominazione
 * completa ('' se non indicata); clientPersonal il segno personale del cliente. missingRate: a ore e senza tariffa, né
 * propria né del cliente. folders sono le cartelle di lavoro abbinate; lastActivity è null se mai lavorato. machineHours e
 * humanHours hanno un valore in ore per ognuna delle otto settimane, dalla più vecchia: due serie distinte, mai da
 * sommare. machineSharedWith elenca i progetti con almeno una cartella in comune, quindi con le stesse ore macchina.
 */
export interface ProjectOverviewLine {
  id: number
  name: string
  fullName: string
  clientId: number | null
  clientName: string | null
  clientPersonal: boolean
  billable: boolean
  billingType: BillingType
  billingClass: BillingClass
  missingRate: boolean
  phase: ProjectPhase | null
  folders: string[]
  lastActivity: ProjectActivity | null
  machineHours: number[]
  humanHours: number[]
  machineSharedWith: ProjectReference[]
  statusText: string
  nextStep: string
  statusUpdatedAt: string | null
}

/**
 * Panoramica dei progetti non archiviati. today è il giorno del servizio (AAAA-MM-GG), weeks i lunedì delle otto settimane,
 * l'ultima in corso; billingClass il filtro applicato, null per tutti. machineTotalHours e humanTotalHours sono i totali
 * per settimana dei progetti elencati, calcolati dal servizio: le ore macchina di una cartella condivisa contano una volta.
 */
export interface ProjectOverview {
  today: string
  weeks: string[]
  billingClass: BillingClass | null
  machineTotalHours: number[]
  humanTotalHours: number[]
  projects: ProjectOverviewLine[]
}

/**
 * Stato di una voce nel diario, deciso dal servizio: fatturata (ha la data di fatturazione, qualunque sia il fatturabile),
 * da fatturare (fatturabile e non fatturata), non fatturabile.
 */
export type DiaryStatus = 'TO_INVOICE' | 'INVOICED' | 'NOT_BILLABLE'

/**
 * Totali di un mese o dell'intero diario, durate in secondi. toInvoiceSeconds comprende le ore da fatturare dei progetti a
 * forfait, contate anche a parte in toInvoiceFixedSeconds; toInvoiceAmount (euro) le esclude: è la somma degli importi
 * delle singole voci a ore, arrotondati come nel file per il cliente.
 */
export interface DiaryTotals {
  entries: number
  seconds: number
  toInvoiceSeconds: number
  toInvoiceAmount: number
  toInvoiceFixedSeconds: number
  invoicedSeconds: number
  notBillableSeconds: number
}

/** Voce del diario con il suo stato. */
export interface DiaryEntry { status: DiaryStatus; entry: Entry }

/** Mese solare del diario (month AAAA-MM), con totali e voci dalla più recente. */
export interface DiaryMonth { month: string; totals: DiaryTotals; entries: DiaryEntry[] }

/**
 * Diario di uno o più progetti, calcolato dal servizio: tutte le voci concluse, dalla più recente, divise per mese.
 * projects sono i progetti chiesti, nello stesso ordine; status il filtro applicato (null: tutte); firstDate e lastDate il
 * giorno (AAAA-MM-GG) della voce più vecchia e della più recente fra quelle mostrate, null senza voci.
 */
export interface ProjectDiary {
  projects: Project[]
  status: DiaryStatus | null
  firstDate: string | null
  lastDate: string | null
  totals: DiaryTotals
  months: DiaryMonth[]
}

/**
 * Orario di lavoro: inizio e fine della giornata e pausa (null se non c'è), orari 'HH:MM' a quarti d'ora; days sono i giorni
 * lavorativi, 1 lunedì … 7 domenica. Il calendario scurisce le ore fuori da qui.
 */
export interface WorkSchedule { start: string; end: string; breakStart: string | null; breakEnd: string | null; days: number[] }

/** Modifica dell'orario: i campi assenti restano com'erano, removeBreak toglie la pausa. */
export interface WorkScheduleBody { start?: string; end?: string; breakStart?: string; breakEnd?: string; removeBreak?: boolean; days?: number[] }

/**
 * Festività nazionale del Paese scelto nelle impostazioni: data 'AAAA-MM-GG' e nome breve nella lingua scelta, quello
 * scritto sul giorno nel calendario («Immacolata»). Nello stesso giorno possono cadere più festività.
 */
export interface Holiday { date: string; name: string }

/** Lingua offerta dal servizio: codice ('it', 'en') e nome scritto nella lingua stessa («Italiano», «English»). */
export interface LanguageOption { code: string; name: string }

/** Paese con un calendario delle festività: codice ISO a due lettere maiuscole ('IT') e nome nella lingua dell'interfaccia. */
export interface CountryOption { code: string; name: string }

/**
 * Impostazioni dell'installazione: lingua dell'interfaccia (e dei testi del servizio e dell'MCP), Paese delle festività
 * (null: nessuna festività) e fuso orario del servizio, con l'elenco delle lingue e dei Paesi disponibili.
 */
export interface Settings {
  language: string
  country: string | null
  timeZone: string
  languages: LanguageOption[]
  countries: CountryOption[]
}

/** Modifica delle impostazioni: i campi assenti restano com'erano; country 'none' toglie il Paese. */
export interface SettingsBody { language?: string; country?: string }

/** Filtro per fatturabilità inviato al servizio: fatturabili, non fatturabili o tutte. */
export type BillableFilter = 'billable' | 'non_billable' | 'all'

/** Filtro per fatturazione inviato al servizio: da fatturare, già fatturate o tutte. */
export type InvoicedFilter = 'uninvoiced' | 'invoiced' | 'all'

export interface ProjectTask { id: number; name: string; projectId: number }
export interface Tag { id: number; name: string }

/** Campi inviati per creare o modificare una voce; nelle modifiche quelli assenti restano com'erano. */
export interface EntryBody {
  description?: string
  internalNote?: string
  start?: string
  end?: string
  projectId?: number | null
  removeProject?: boolean
  taskId?: number | null
  removeTask?: boolean
  tagIds?: number[]
  billable?: boolean
}

/**
 * Filtro dell'esportazione e della fatturazione. Date AAAA-MM-GG, estremi compresi; projectIds vuoto o null vale «tutti»,
 * 0 indica le voci senza progetto; invoiceReferenceFilter null vale «qualsiasi», '' «senza riferimento».
 */
export interface ExportFilter {
  clientId?: number | null
  projectIds?: number[] | null
  billable?: BillableFilter
  from?: string | null
  to?: string | null
  invoiced?: InvoicedFilter
  invoiceDate?: string | null
  invoiceReferenceFilter?: string | null
  /** Solo le voci con almeno una di queste etichette; vuoto o null vale «tutte». */
  tagIds?: number[] | null
  /** Solo le voci la cui descrizione contiene questo testo. */
  text?: string | null
  /** Colonna delle etichette di ogni voce nel file e nell'anteprima; le righe restano una per voce. */
  includeTags?: boolean
}

/** Richiesta del file Excel; con forInvoice le voci del file diventano fatturate con la data e il riferimento indicati. */
export interface ExportFileRequest extends ExportFilter {
  /** Colonna «Data» nel file, prima della descrizione, con il giorno di ogni voce. */
  includeDates?: boolean
  forInvoice?: boolean
  invoicedOn?: string
  invoiceReference?: string
}

/**
 * Riga di un progetto nell'anteprima: una per voce, come nel file e nello stesso ordine, dalla più recente. id è la voce,
 * start ed end il suo inizio e la sua fine nel fuso dell'utente, con lo scostamento; tags (nomi separati da virgola) è vuoto
 * senza includeTags. billable, invoicedOn (AAAA-MM-GG, null se non fatturata) e invoiceReference servono al grafico dei giorni.
 */
export interface ExportLine {
  id: number
  start: string
  end: string
  description: string
  seconds: number
  amount: number
  tags: string
  billable: boolean
  invoicedOn: string | null
  invoiceReference: string | null
}

/**
 * Un progetto nell'anteprima; projectId 0 raccoglie le voci senza progetto. Importi in euro, tariffa in centesimi.
 * hourlyRateCents è la tariffa che vale (rateInherited: viene dal cliente). Un forfait ha tariffa null, importo 0 in
 * progetto e righe, resta fuori dai totali e porta fixedLabel e fixedAmount solo come informazione.
 * color è il colore che vale per il progetto, clientColor quello del suo cliente. billableSeconds sono le ore delle sole
 * voci fatturabili: zero vuol dire che il progetto, con questi filtri, non ha nulla da fatturare.
 */
export interface ExportProjectPreview {
  projectId: number
  name: string
  fullName: string
  title: string
  color: string
  clientColor: string
  contactPerson: string
  entries: number
  seconds: number
  billableSeconds: number
  hourlyRateCents: number | null
  rateInherited: boolean
  billingType: BillingType
  fixedLabel: string
  fixedAmount: number | null
  amount: number
  missingFullName: boolean
  missingContactPerson: boolean
  missingRate: boolean
  lines: ExportLine[]
}

/** Progetti di un cliente nell'anteprima; clientId null raccoglie quelli senza cliente. */
export interface ExportClientGroup {
  clientId: number | null
  clientName: string | null
  clientFullName: string
  seconds: number
  amount: number
  projects: ExportProjectPreview[]
}

/** Anteprima di ciò che finirebbe nel file con un certo filtro; billableSeconds sono le ore delle sole voci fatturabili. */
export interface ExportPreview {
  entries: number
  seconds: number
  hours: number
  billableSeconds: number
  amount: number
  firstDate: string | null
  lastDate: string | null
  clients: ExportClientGroup[]
  warnings: string[]
}

/** Voci fatturate insieme: stessa data di fatturazione, stesso riferimento, stesso cliente. */
export interface InvoiceGroup {
  invoicedOn: string
  reference: string | null
  clientId: number | null
  clientName: string | null
  clientFullName: string
  projects: string[]
  projectIds: number[]
  entries: number
  seconds: number
  hours: number
  amount: number
  entryIds: number[]
}

/**
 * Riga del confronto fra ore macchina (il lavoro di Claude) e ore uomo per giorno e gruppo di progetti: i progetti della
 * cartella di lavoro, di solito uno solo, con i nomi uniti da « + » in projectName e clientName. Con projectIds vuoto la
 * riga è una cartella non abbinata (folder) e non ha ore uomo. uncovered segnala un giorno «scoperto»: ore macchina sopra
 * la soglia, nessuna ora uomo sui progetti del gruppo, almeno un progetto non personale e riga non ignorata. Durate in secondi.
 */
export interface MachineComparisonLine {
  date: string
  projectIds: number[]
  projectName: string | null
  clientName: string | null
  folder: string | null
  sessions: number
  machineSeconds: number
  machineHours: number
  humanSeconds: number
  humanHours: number
  uncovered: boolean
  /** Riga di una cartella temporanea: le ore restano, ma non si abbina. */
  temporary: boolean
  /** Giorno che l'utente ha chiesto di non vedere più per tutti i progetti della riga: mai scoperto. */
  dismissed: boolean
}

/** Confronto di un periodo, estremi compresi; minimumMinutes è la soglia dei giorni scoperti. */
export interface MachineComparison { from: string; to: string; onlyUncovered: boolean; minimumMinutes: number; lines: MachineComparisonLine[] }

/** Intervallo di lavoro di una sessione, con gli orari nel fuso dell'utente. */
export interface MachineInterval { start: string; end: string; seconds: number }

/** Sessione di Claude Code registrata dallo script, limitata agli intervalli del periodo chiesto; projectIds sono i progetti della sua cartella. */
export interface MachineSession {
  sessionId: string
  folder: string
  gitBranch: string
  projectIds: number[]
  projectName: string | null
  clientName: string | null
  date: string
  start: string
  end: string
  seconds: number
  hours: number
  intervals: MachineInterval[]
  scriptVersion: string
  recordedAt: string
}

/** Progetto abbinato a una cartella di lavoro; clientPersonal è vero se il suo cliente è personale. */
export interface MachineFolderProject { projectId: number; projectName: string; clientName: string | null; clientPersonal: boolean }

/** Cartella di lavoro abbinata a uno o più progetti alla pari, in ordine di nome: vale anche per le cartelle che contiene. */
export interface MachineFolderLink { id: number; folder: string; projects: MachineFolderProject[] }

/**
 * Cartella con ore macchina e senza abbinamento, con il tempo totale e il primo e l'ultimo giorno. temporary: cartella
 * temporanea (appoggio di una sessione, area di prova di Claude Desktop), che non si abbina mai; anomaly: temporanea, usata
 * in più giorni e non ignorata, sta diventando un progetto vero; dismissed: l'utente ha chiesto di non vederne più la
 * segnalazione; titles: titoli delle sue sessioni, dalla più recente, al massimo 5.
 */
export interface UnmatchedFolder {
  folder: string
  sessions: number
  seconds: number
  hours: number
  firstDate: string
  lastDate: string
  temporary: boolean
  anomaly: boolean
  dismissed: boolean
  titles: string[]
}

/**
 * Errore restituito dal servizio: il suo messaggio, se c'è, altrimenti il codice della risposta; status è il codice HTTP.
 * Il 409 è il solo cambio di cliente rifiutato per le voci fatturate, da cui si può derivare un progetto nuovo;
 * le altre regole violate arrivano con 400.
 */
export class ApiError extends Error {
  readonly status: number
  constructor(message: string, status: number) {
    super(message)
    this.status = status
  }
}

/** Vero se l'errore è il rifiuto del cambio di cliente di un progetto con voci fatturate. */
export const isClientChangeRefused = (failure: unknown): failure is ApiError => failure instanceof ApiError && failure.status === 409

async function failure(response: Response): Promise<ApiError> {
  const detail = (await response.json().catch(() => null)) as { message?: string } | null
  return new ApiError(detail?.message ?? i18n.global.t('errors.serviceStatus', { status: response.status }), response.status)
}

const send = (method: string, path: string, body?: unknown) => fetch(`/api${path}`, {
  method,
  headers: { 'Content-Type': 'application/json' },
  body: body === undefined ? undefined : JSON.stringify(body),
})

async function call<T>(method: string, path: string, body?: unknown): Promise<T> {
  const response = await send(method, path, body)
  if (!response.ok) throw await failure(response)
  return (response.status === 204 ? undefined : await response.json()) as T
}

/**
 * Nome del file indicato dal servizio in Content-Disposition, nella forma codificata se presente; senza, un nome di
 * riserva nella lingua dell'interfaccia.
 */
function fileName(disposition: string | null): string {
  const encoded = /filename\*\s*=\s*UTF-8''([^;]+)/i.exec(disposition ?? '')?.[1]
  if (encoded) return decodeURIComponent(encoded.trim())
  return /filename\s*=\s*"?([^";]+)"?/i.exec(disposition ?? '')?.[1]?.trim() || i18n.global.t('common.exportFileName')
}

/** Chiede un file con una POST e lo fa scaricare dal browser con il nome dato dal servizio; restituisce quel nome. */
async function download(path: string, body: unknown): Promise<string> {
  const response = await send('POST', path, body)
  if (!response.ok) throw await failure(response)
  const name = fileName(response.headers.get('Content-Disposition'))
  const url = URL.createObjectURL(await response.blob())
  const link = document.createElement('a')
  link.href = url
  link.download = name
  document.body.append(link)
  link.click()
  link.remove()
  // Alcuni browser leggono il file solo dopo il clic, in un secondo momento: lo si libera più tardi, come fa FileSaver.js.
  setTimeout(() => URL.revokeObjectURL(url), 60_000)
  return name
}

/** Stato del timer, che si avvia e si ferma solo dall'MCP; entry è la voce in corso, null se il timer è fermo. */
export interface TimerStatus { running: boolean; entry: Entry | null }

export const api = {
  timer: () => call<TimerStatus>('GET', '/timer'),
  entries: (from: string, to: string) => call<Entry[]>('GET', `/entries?from=${from}&to=${to}`),
  addEntry: (body: EntryBody) => call<Entry>('POST', '/entries', body),
  updateEntry: (id: number, body: EntryBody) => call<Entry>('PATCH', `/entries/${id}`, body),
  deleteEntry: (id: number) => call<void>('DELETE', `/entries/${id}`),
  clearInvoice: (entryIds: number[]) => call<{ cleared: number }>('POST', '/entries/clear-invoice', { entryIds }),
  exportPreview: (filter: ExportFilter) => call<ExportPreview>('POST', '/export/preview', filter),
  exportFile: (request: ExportFileRequest) => download('/export/file', request),
  invoices: () => call<InvoiceGroup[]>('GET', '/invoices'),
  setInvoiceReference: (entryIds: number[], reference: string) => call<{ updated: number }>('POST', '/invoices/reference', { entryIds, reference }),
  projects: (includeArchived = false) => call<Project[]>('GET', `/projects?includeArchived=${includeArchived}`),
  addProject: (body: ProjectBody) => call<Project>('POST', '/projects', body),
  updateProject: (id: number, body: ProjectBody) => call<Project>('PATCH', `/projects/${id}`, body),
  archiveProject: (id: number, archived: boolean) => call<Project>('POST', `/projects/${id}/archive`, { archived }),
  deriveProject: (id: number, clientId: number, name: string) => call<ProjectDerivation>('POST', `/projects/${id}/derive`, { clientId, name }),
  projectOverview: (billingClass: BillingClass | null) =>
    call<ProjectOverview>('GET', `/project-overview${billingClass === null ? '' : `?billingClass=${billingClass}`}`),
  diary: (projectIds: number[], status: DiaryStatus | null) =>
    call<ProjectDiary>('GET', `/diary?${projectIds.map((id) => `projectIds=${id}`).join('&')}${status === null ? '' : `&status=${status}`}`),
  clients: (includeArchived = false) => call<Client[]>('GET', `/clients?includeArchived=${includeArchived}`),
  addClient: (body: ClientBody) => call<Client>('POST', '/clients', body),
  updateClient: (id: number, body: ClientBody) => call<Client>('PATCH', `/clients/${id}`, body),
  archiveClient: (id: number, archived: boolean) => call<Client>('POST', `/clients/${id}/archive`, { archived }),
  tasks: () => call<ProjectTask[]>('GET', '/tasks'),
  workSchedule: () => call<WorkSchedule>('GET', '/work-schedule'),
  updateWorkSchedule: (body: WorkScheduleBody) => call<WorkSchedule>('PUT', '/work-schedule', body),
  holidays: (from: string, to: string) => call<Holiday[]>('GET', `/holidays?from=${from}&to=${to}`),
  settings: () => call<Settings>('GET', '/settings'),
  updateSettings: (body: SettingsBody) => call<Settings>('PATCH', '/settings', body),
  tags: () => call<Tag[]>('GET', '/tags'),
  machineComparison: (from: string, to: string, onlyUncovered: boolean) =>
    call<MachineComparison>('GET', `/machine-hours/comparison?from=${from}&to=${to}&onlyUncovered=${onlyUncovered}`),
  machineSessions: (from: string, to: string, projectId: number) =>
    call<MachineSession[]>('GET', `/machine-hours/sessions?from=${from}&to=${to}&projectId=${projectId}`),
  deleteMachineSession: (sessionId: string) => call<void>('DELETE', `/machine-hours/sessions/${encodeURIComponent(sessionId)}`),
  machineFolders: () => call<MachineFolderLink[]>('GET', '/machine-hours/folders'),
  linkMachineFolder: (folder: string, projectId: number) => call<MachineFolderLink>('POST', '/machine-hours/folders', { folder, projectId }),
  unlinkMachineFolderProject: (id: number, projectId: number) => call<void>('DELETE', `/machine-hours/folders/${id}/projects/${projectId}`),
  unmatchedMachineFolders: () => call<UnmatchedFolder[]>('GET', '/machine-hours/unmatched-folders'),
}
