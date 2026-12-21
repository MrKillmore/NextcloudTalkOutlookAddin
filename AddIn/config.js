/*
 * Deployment-Konfiguration des Add-ins.
 *
 * Dies ist die einzige Datei, die beim Ausrollen angepasst werden muss. Der Origin
 * von backendUrl muss in der Backend-Konfiguration unter AddIn:AllowedOrigins
 * eingetragen sein, sonst blockiert der Browser die Aufrufe per CORS.
 */
window.NEXTCLOUD_TALK_CONFIG = {
  // TODO Produktivbetrieb: interne URL des .NET-Backends eintragen.
  backendUrl: "https://addin.example.com",
};
