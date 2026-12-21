/* global Office, window, fetch */

/*
 * Gemeinsame Helfer für Taskpane und Function Command.
 *
 * Office.js ist durchgängig callback-basiert; hier wird es einmal in Promises
 * verpackt, damit der Rest des Add-ins mit async/await lesbar bleibt.
 */
(function (global) {
  "use strict";

  /*
   * Das Handle liegt in den RoamingSettings, also im Postfach des Benutzers: es
   * wandert damit auf jeden Rechner mit, an dem er Outlook nutzt. Es ist bewusst
   * nur ein undurchsichtiger Verweis - das Nextcloud-App-Passwort selbst bleibt
   * im Backend.
   */
  var HANDLE_KEY = "nextcloudTalkHandle";
  var LOGIN_NAME_KEY = "nextcloudTalkLoginName";
  var HANDLE_HEADER = "X-Nextcloud-Talk-Handle";

  function backendUrl(path) {
    var config = global.NEXTCLOUD_TALK_CONFIG || {};
    var base = (config.backendUrl || "").replace(/\/+$/, "");
    return base + path;
  }

  function getStoredAccount() {
    var settings = Office.context.roamingSettings;
    var handle = settings.get(HANDLE_KEY);

    if (!handle) {
      return null;
    }

    return { handle: handle, loginName: settings.get(LOGIN_NAME_KEY) || "" };
  }

  function saveAccount(handle, loginName) {
    var settings = Office.context.roamingSettings;
    settings.set(HANDLE_KEY, handle);
    settings.set(LOGIN_NAME_KEY, loginName || "");
    return saveRoamingSettings();
  }

  function clearAccount() {
    var settings = Office.context.roamingSettings;
    settings.remove(HANDLE_KEY);
    settings.remove(LOGIN_NAME_KEY);
    return saveRoamingSettings();
  }

  function saveRoamingSettings() {
    return new Promise(function (resolve, reject) {
      Office.context.roamingSettings.saveAsync(function (result) {
        if (result.status === Office.AsyncResultStatus.Succeeded) {
          resolve();
        } else {
          reject(new Error("Einstellungen konnten nicht gespeichert werden: " + result.error.message));
        }
      });
    });
  }

  /*
   * Ruft das Backend auf und übersetzt Fehlerantworten in Exceptions mit einer
   * Meldung, die dem Benutzer angezeigt werden kann. Ein 401 bedeutet immer:
   * Nextcloud-Verbindung erneuern.
   */
  async function callBackend(path, options) {
    var settings = options || {};
    var headers = { "Content-Type": "application/json" };

    if (settings.handle) {
      headers[HANDLE_HEADER] = settings.handle;
    }

    var response;
    try {
      response = await fetch(backendUrl(path), {
        method: settings.method || "GET",
        headers: headers,
        body: settings.body ? JSON.stringify(settings.body) : undefined,
      });
    } catch (error) {
      throw new BackendError(
        "Das Nextcloud-Add-in-Backend ist nicht erreichbar.",
        0
      );
    }

    if (response.status === 204) {
      return null;
    }

    var payload = await readJsonSafely(response);

    if (!response.ok) {
      throw new BackendError(describeProblem(payload, response), response.status);
    }

    return payload;
  }

  async function readJsonSafely(response) {
    try {
      return await response.json();
    } catch (error) {
      return null;
    }
  }

  function describeProblem(payload, response) {
    if (payload && payload.detail) {
      return payload.detail;
    }

    if (payload && payload.errors) {
      var messages = [];
      Object.keys(payload.errors).forEach(function (key) {
        messages = messages.concat(payload.errors[key]);
      });
      if (messages.length > 0) {
        return messages.join(" ");
      }
    }

    if (response.status === 401) {
      return "Die Nextcloud-Verbindung ist abgelaufen. Bitte neu verbinden.";
    }

    return "Unerwarteter Fehler (" + response.status + ").";
  }

  function BackendError(message, status) {
    this.name = "BackendError";
    this.message = message;
    this.status = status;
    this.needsLogin = status === 401;
  }

  BackendError.prototype = Object.create(Error.prototype);
  BackendError.prototype.constructor = BackendError;

  /* Verpackt eine Office.js-Methode mit Callback in ein Promise. */
  function promisify(call) {
    return new Promise(function (resolve, reject) {
      call(function (result) {
        if (result.status === Office.AsyncResultStatus.Succeeded) {
          resolve(result.value);
        } else {
          reject(new Error(result.error ? result.error.message : "Unbekannter Office-Fehler."));
        }
      });
    });
  }

  global.TalkAddIn = {
    HANDLE_HEADER: HANDLE_HEADER,
    backendUrl: backendUrl,
    getStoredAccount: getStoredAccount,
    saveAccount: saveAccount,
    clearAccount: clearAccount,
    callBackend: callBackend,
    promisify: promisify,
    BackendError: BackendError,
  };
})(window);
