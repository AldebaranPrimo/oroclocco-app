// Preparazione comune delle prove nel browser, eseguita una volta da Playwright dopo l'avvio del servizio e prima di ogni
// prova (globalSetup in playwright.config.ts). Un database nuovo parte in inglese e senza Paese: le prove controllano le
// scritte italiane e le festività italiane, quindi qui si salvano lingua «it» e Paese «IT». Le prove che cambiano lingua o
// Paese (lingue.spec.ts) li rimettono così alla fine.
import type { FullConfig } from '@playwright/test'

/**
 * Salva lingua italiana e Paese Italia con PATCH /api/settings sull'indirizzo delle prove (baseURL della configurazione,
 * così vale anche per una configurazione temporanea su un'altra porta). Lancia un errore se il servizio rifiuta.
 */
export default async function prepare(config: FullConfig): Promise<void> {
  const baseURL = config.projects[0]?.use.baseURL
  if (!baseURL) throw new Error('baseURL mancante nella configurazione di Playwright')
  const response = await fetch(new URL('/api/settings', baseURL), {
    method: 'PATCH',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ language: 'it', country: 'IT' }),
  })
  if (!response.ok) throw new Error(`/api/settings: ${response.status} ${await response.text()}`)
}
