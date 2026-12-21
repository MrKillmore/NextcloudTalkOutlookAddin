/* global Office, document, window, TalkAddIn */

/*
 * Taskpane "Nextcloud-Konto": verbindet das Add-in über Nextcloud Login Flow v2
 * mit dem Konto des Benutzers und trennt die Verbindung wieder.
 *
 * Ablauf der Anmeldung:
 *   1. Backend startet den Vorgang und liefert eine Anmelde-URL.
 *   2. Die URL öffnet sich in einem Office-Dialog - einem echten Browserfenster,
 *      in dem auch 2FA und SSO funktionieren.
 *   3. Das Taskpane fragt das Backend zyklisch, ob der Benutzer fertig ist.
 *
 * Der Dialog zeigt eine Nextcloud-Seite und kann deshalb nicht mit dem Add-in
 * sprechen (fremde Domain). Das Pollen ersetzt diese Rückmeldung.
 */
(function () {
  "use strict";

  var POLL_INTERVAL_MS = 2000;

  var loginDialog = null;
  var pollTimer = null;

  Office.onReady(function () {
    document.getElementById("connectBtn").addEventListener("click", onConnectClicked);
    document.getElementById("disconnectBtn").addEventListener("click", onDisconnectClicked);
    refreshStatus();
  });

  async function refreshStatus() {
    var account = TalkAddIn.getStoredAccount();

    if (!account) {
      showDisconnected("Noch nicht mit Nextcloud verbunden.");
      return;
    }

    setStatus("Verbindung wird geprüft …", "loading");

    try {
      // Prüft, ob das gespeicherte App-Passwort noch gilt - sonst merkt der
      // Benutzer das erst mitten im Anlegen einer Besprechung.
      var session = await TalkAddIn.callBackend("/api/session", { handle: account.handle });
      showConnected(session.loginName);
    } catch (error) {
      if (error instanceof TalkAddIn.BackendError && error.needsLogin) {
        await TalkAddIn.clearAccount();
        showDisconnected("Die Verbindung ist abgelaufen. Bitte neu verbinden.");
        return;
      }

      // Backend nicht erreichbar: die gespeicherte Verbindung bleibt bestehen,
      // denn sie ist vermutlich in Ordnung.
      showConnected(account.loginName);
      showMessage(error.message, "error");
    }
  }

  async function onConnectClicked() {
    clearMessage();
    setButtonsEnabled(false);
    setStatus("Anmeldung wird vorbereitet …", "loading");

    try {
      var login = await TalkAddIn.callBackend("/api/login/start", { method: "POST" });

      openLoginDialog(login.loginUrl);
      startPolling(login.loginId);
    } catch (error) {
      setButtonsEnabled(true);
      showDisconnected("Noch nicht mit Nextcloud verbunden.");
      showMessage(error.message, "error");
    }
  }

  function openLoginDialog(loginUrl) {
    setStatus("Bitte im Anmeldefenster bei Nextcloud anmelden …", "loading");

    Office.context.ui.displayDialogAsync(
      loginUrl,
      { height: 60, width: 40, promptBeforeOpen: false },
      function (result) {
        if (result.status !== Office.AsyncResultStatus.Succeeded) {
          stopPolling();
          setButtonsEnabled(true);
          showDisconnected("Noch nicht mit Nextcloud verbunden.");
          showMessage("Das Anmeldefenster konnte nicht geöffnet werden: " + result.error.message, "error");
          return;
        }

        loginDialog = result.value;

        // Schließt der Benutzer das Fenster selbst, wird nicht weiter gepollt.
        loginDialog.addEventHandler(Office.EventType.DialogEventReceived, function () {
          loginDialog = null;
          if (pollTimer) {
            stopPolling();
            setButtonsEnabled(true);
            showDisconnected("Anmeldung abgebrochen.");
          }
        });
      }
    );
  }

  function startPolling(loginId) {
    stopPolling();

    pollTimer = window.setInterval(async function () {
      try {
        var result = await TalkAddIn.callBackend("/api/login/" + encodeURIComponent(loginId));

        if (result.status === "pending") {
          return;
        }

        stopPolling();
        closeLoginDialog();
        setButtonsEnabled(true);

        if (result.status === "completed") {
          await TalkAddIn.saveAccount(result.handle, result.loginName);
          showConnected(result.loginName);
          showMessage("Verbindung hergestellt.", "success");
          return;
        }

        showDisconnected("Noch nicht mit Nextcloud verbunden.");
        showMessage("Die Anmeldung ist abgelaufen. Bitte erneut versuchen.", "error");
      } catch (error) {
        stopPolling();
        closeLoginDialog();
        setButtonsEnabled(true);
        showDisconnected("Noch nicht mit Nextcloud verbunden.");
        showMessage(error.message, "error");
      }
    }, POLL_INTERVAL_MS);
  }

  function stopPolling() {
    if (pollTimer) {
      window.clearInterval(pollTimer);
      pollTimer = null;
    }
  }

  function closeLoginDialog() {
    if (loginDialog) {
      loginDialog.close();
      loginDialog = null;
    }
  }

  async function onDisconnectClicked() {
    clearMessage();
    setButtonsEnabled(false);

    var account = TalkAddIn.getStoredAccount();

    try {
      if (account) {
        // Widerruft das App-Passwort in Nextcloud, nicht nur lokal.
        await TalkAddIn.callBackend("/api/session", { method: "DELETE", handle: account.handle });
      }
    } catch (error) {
      showMessage(
        "Das App-Passwort konnte in Nextcloud nicht widerrufen werden. Es lässt sich " +
        "dort unter Einstellungen → Sicherheit entfernen.",
        "error"
      );
    } finally {
      await TalkAddIn.clearAccount();
      setButtonsEnabled(true);
      showDisconnected("Verbindung getrennt.");
    }
  }

  function showConnected(loginName) {
    setStatus("Verbunden als " + (loginName || "unbekannt") + ".", "success");
    document.getElementById("connectBtn").hidden = true;
    document.getElementById("disconnectBtn").hidden = false;
  }

  function showDisconnected(text) {
    setStatus(text, "idle");
    document.getElementById("connectBtn").hidden = false;
    document.getElementById("disconnectBtn").hidden = true;
  }

  function setStatus(text, kind) {
    var element = document.getElementById("status-text");
    element.textContent = text;
    element.className = "status-" + kind;
  }

  function setButtonsEnabled(enabled) {
    document.getElementById("connectBtn").disabled = !enabled;
    document.getElementById("disconnectBtn").disabled = !enabled;
  }

  function showMessage(text, kind) {
    var element = document.getElementById("message");
    element.textContent = text;
    element.className = "status-" + kind;
  }

  function clearMessage() {
    showMessage("", "idle");
  }
})();
