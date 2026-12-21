// Prove del calendario in un browser vero, sul servizio compilato e con un database temporaneo creato a ogni esecuzione.
// Prima di lanciarle servono «npm run build» e «dotnet build». Il database nuovo parte in inglese: tests/preparazione.ts,
// eseguito dopo l'avvio del servizio, lo mette in italiano con le festività italiane.
import { defineConfig } from '@playwright/test'
import { mkdtempSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join, resolve } from 'node:path'

const PORT = 5201

export default defineConfig({
  testDir: 'tests',
  workers: 1,
  // Playwright avvia webServer prima di globalSetup: la preparazione trova il servizio già in ascolto.
  globalSetup: './tests/preparazione.ts',
  use: { baseURL: `http://127.0.0.1:${PORT}`, viewport: { width: 1280, height: 900 }, timezoneId: 'Europe/Rome', locale: 'it-IT' },
  webServer: {
    // La porta si passa come argomento: la variabile ASPNETCORE_URLS perderebbe contro «Urls» di appsettings.json.
    command: `dotnet "${resolve('../src/Oroclocco/bin/Debug/net10.0/Oroclocco.dll')}" --urls http://127.0.0.1:${PORT}`,
    url: `http://127.0.0.1:${PORT}/`,
    reuseExistingServer: false,
    env: {
      OROCLOCCO_DB: join(mkdtempSync(join(tmpdir(), 'oroclocco-e2e-')), 'prova.db'),
    },
  },
})
