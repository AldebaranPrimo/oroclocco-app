// Service worker di Oroclocco: serve solo a mostrare gli avvisi del sistema, perché sul telefono è l'unica strada che
// funziona, e a riportare in primo piano la pagina aperta (o ad aprirne una) quando si tocca un avviso. Non intercetta
// le richieste e non conserva copie delle pagine: l'interfaccia resta sempre quella servita dal servizio.
self.addEventListener('notificationclick', (event) => {
  event.notification.close()
  event.waitUntil(self.clients.matchAll({ type: 'window', includeUncontrolled: true }).then((windows) => {
    const open = windows.find((client) => 'focus' in client)
    return open ? open.focus() : self.clients.openWindow('/')
  }))
})
