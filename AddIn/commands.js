/* global Office, window, TalkAddIn */

/*
 * Function Command hinter dem Ribbon-Button "Talk-Raum hinzufügen".
 *
 * Läuft ohne sichtbare Oberfläche: Outlook lädt commands.html, ruft
 * addTalkMeeting auf und beendet die Laufzeit, sobald event.completed() kommt.
 * Rückmeldungen laufen deshalb über die Infoleiste des Besprechungsfensters.
 */
(function () {
  "use strict";

  var NOTIFICATION_KEY = "nextcloudTalk";

  /* Outlook kürzt Infoleisten-Meldungen hart bei 150 Zeichen. */
  var MAX_NOTIFICATION_LENGTH = 150;

  /*
   * Auf dem Termin vermerkt, welcher Raum bereits angelegt wurde. Ohne das legt
   * ein zweiter Klick einen zweiten Raum an, und im Text stünden zwei Links.
   */
  var ROOM_URL_PROPERTY = "nextcloudTalkRoomUrl";
  var ROOM_TOKEN_PROPERTY = "nextcloudTalkRoomToken";

  /* Markierung des eingefuegten Textblocks, damit er entfernbar bleibt. */
  var BLOCK_START = "<!--NextcloudTalkStart-->";
  var BLOCK_END = "<!--NextcloudTalkEnd-->";

  Office.onReady(function () {
    Office.actions.associate("addTalkMeeting", addTalkMeeting);
    Office.actions.associate("removeTalkMeeting", removeTalkMeeting);
  });

  async function addTalkMeeting(event) {
    try {
      var account = TalkAddIn.getStoredAccount();

      if (!account) {
        notify("Bitte zuerst über 'Nextcloud-Konto' im Menüband anmelden.", true);
        return;
      }

      var item = Office.context.mailbox.item;
      var customProperties = await TalkAddIn.promisify(function (callback) {
        item.loadCustomPropertiesAsync(callback);
      });

      var existingRoomUrl = customProperties.get(ROOM_URL_PROPERTY);
      if (existingRoomUrl) {
        notify("Diese Besprechung hat bereits einen Talk-Raum.", false);
        return;
      }

      notify("Talk-Raum wird angelegt …", false);

      var appointment = await readAppointment(item);
      var meeting = await TalkAddIn.callBackend("/api/meetings", {
        method: "POST",
        handle: account.handle,
        body: appointment,
      });

      await writeMeetingIntoAppointment(item, meeting);

      customProperties.set(ROOM_URL_PROPERTY, meeting.roomUrl);
      customProperties.set(ROOM_TOKEN_PROPERTY, meeting.roomToken);
      await TalkAddIn.promisify(function (callback) {
        customProperties.saveAsync(callback);
      });

      notify(summarize(meeting), false);
    } catch (error) {
      var message = error && error.message ? error.message : "Unbekannter Fehler.";

      if (error instanceof TalkAddIn.BackendError && error.needsLogin) {
        message = "Nextcloud-Verbindung abgelaufen – bitte unter 'Nextcloud-Konto' neu anmelden.";
      }

      notify(message, true);
    } finally {
      // Ohne completed() bleibt der Ribbon-Button dauerhaft im Ladezustand.
      event.completed();
    }
  }

  /*
   * Loescht den Talk-Raum und nimmt den Link wieder aus der Einladung.
   *
   * Bewusst ein eigener Knopf statt Automatik: Outlook kann dem Add-in nicht
   * mitteilen, dass ein Termin abgesagt wurde. Dafuer braeuchte es ereignisbasierte
   * Aktivierung ab Requirement Set 1.10, und Exchange on-premises reicht nur bis 1.5.
   */
  async function removeTalkMeeting(event) {
    try {
      var account = TalkAddIn.getStoredAccount();

      if (!account) {
        notify("Bitte zuerst über 'Nextcloud-Konto' im Menüband anmelden.", true);
        return;
      }

      var item = Office.context.mailbox.item;
      var customProperties = await TalkAddIn.promisify(function (callback) {
        item.loadCustomPropertiesAsync(callback);
      });

      var token = customProperties.get(ROOM_TOKEN_PROPERTY);
      if (!token) {
        notify("Zu dieser Besprechung ist kein Talk-Raum vermerkt.", true);
        return;
      }

      notify("Talk-Raum wird entfernt …", false);

      await TalkAddIn.callBackend("/api/meetings/" + encodeURIComponent(token), {
        method: "DELETE",
        handle: account.handle,
      });

      // Der Raum ist weg - der Vermerk muss auch dann verschwinden, wenn sich der
      // Textblock nicht mehr findet. Sonst bleibt der Termin dauerhaft blockiert.
      customProperties.remove(ROOM_URL_PROPERTY);
      customProperties.remove(ROOM_TOKEN_PROPERTY);
      await TalkAddIn.promisify(function (callback) {
        customProperties.saveAsync(callback);
      });

      var blockRemoved = await removeMeetingBlockFromBody(item);

      notify(
        blockRemoved
          ? "Talk-Raum entfernt."
          : "Talk-Raum gelöscht. Der Link im Text musste stehen bleiben – bitte von Hand entfernen.",
        !blockRemoved
      );
    } catch (error) {
      var message = error && error.message ? error.message : "Unbekannter Fehler.";

      if (error instanceof TalkAddIn.BackendError && error.needsLogin) {
        message = "Nextcloud-Verbindung abgelaufen – bitte unter 'Nextcloud-Konto' neu anmelden.";
      }

      notify(message, true);
    } finally {
      event.completed();
    }
  }

  async function removeMeetingBlockFromBody(item) {
    var body = await TalkAddIn.promisify(function (callback) {
      item.body.getAsync(Office.CoercionType.Html, callback);
    });

    var cleaned = removeMeetingBlock(body);
    if (cleaned === null) {
      return false;
    }

    await TalkAddIn.promisify(function (callback) {
      item.body.setAsync(cleaned, { coercionType: Office.CoercionType.Html }, callback);
    });

    return true;
  }

  async function readAppointment(item) {
    var results = await Promise.all([
      TalkAddIn.promisify(function (callback) { item.subject.getAsync(callback); }),
      TalkAddIn.promisify(function (callback) { item.start.getAsync(callback); }),
      TalkAddIn.promisify(function (callback) { item.end.getAsync(callback); }),
      TalkAddIn.promisify(function (callback) { item.requiredAttendees.getAsync(callback); }),
      TalkAddIn.promisify(function (callback) { item.optionalAttendees.getAsync(callback); }),
    ]);

    return {
      subject: results[0] || "",
      start: toIsoOrNull(results[1]),
      end: toIsoOrNull(results[2]),
      attendees: collectAddresses(results[3], results[4]),
      // Outlook führt den Organisator oft in der Teilnehmerliste. Er besitzt den
      // Raum bereits; ohne diese Angabe wuerde er als Gast erneut eingeladen.
      organizerEmail: Office.context.mailbox.userProfile.emailAddress || null,
    };
  }

  function toIsoOrNull(value) {
    return value instanceof Date ? value.toISOString() : null;
  }

  function collectAddresses() {
    var addresses = [];

    Array.prototype.forEach.call(arguments, function (recipients) {
      (recipients || []).forEach(function (recipient) {
        if (recipient && recipient.emailAddress) {
          addresses.push(recipient.emailAddress);
        }
      });
    });

    return addresses;
  }

  async function writeMeetingIntoAppointment(item, meeting) {
    var body = await TalkAddIn.promisify(function (callback) {
      item.body.getAsync(Office.CoercionType.Html, callback);
    });

    await TalkAddIn.promisify(function (callback) {
      item.body.setAsync(
        body + buildMeetingBlock(meeting),
        { coercionType: Office.CoercionType.Html },
        callback
      );
    });

    await setLocationIfEmpty(item, meeting.roomUrl);
  }

  /*
   * Der Ort wird nur gesetzt, wenn er leer ist: ein bereits eingetragener
   * Besprechungsraum ist wichtiger als der Link, der ohnehin im Text steht.
   */
  async function setLocationIfEmpty(item, roomUrl) {
    var location = await TalkAddIn.promisify(function (callback) {
      item.location.getAsync(callback);
    });

    if (location && location.trim().length > 0) {
      return;
    }

    await TalkAddIn.promisify(function (callback) {
      item.location.setAsync(roomUrl, callback);
    });
  }

  function buildMeetingBlock(meeting) {
    var url = escapeHtml(meeting.roomUrl);

    // Die Marker erlauben es, den Block spaeter wieder herauszuschneiden. Outlook
    // laesst HTML-Kommentare in aller Regel stehen; verlassen wir uns nicht darauf,
    // siehe removeMeetingBlock.
    return [
      BLOCK_START,
      "<br><hr>",
      "<p><strong>Nextcloud Talk</strong><br>",
      '<a href="' + url + '">' + url + "</a></p>",
      "<p>Externe Teilnehmer können dem Raum über diesen Link ohne Konto beitreten.</p>",
      BLOCK_END,
    ].join("");
  }

  /*
   * Schneidet den eingefuegten Block wieder heraus. Findet sich der Marker nicht
   * mehr - etwa weil der Text zwischendurch durch ein anderes Programm lief -,
   * bleibt der Text unveraendert und der Aufrufer sagt das dem Benutzer, statt
   * still etwas Falsches zu loeschen.
   */
  function removeMeetingBlock(html) {
    var start = html.indexOf(BLOCK_START);
    var end = html.indexOf(BLOCK_END);

    if (start === -1 || end === -1 || end < start) {
      return null;
    }

    return html.slice(0, start) + html.slice(end + BLOCK_END.length);
  }

  function escapeHtml(value) {
    return String(value)
      .replace(/&/g, "&amp;")
      .replace(/</g, "&lt;")
      .replace(/>/g, "&gt;")
      .replace(/"/g, "&quot;");
  }

  function summarize(meeting) {
    var invitations = meeting.invitations || {};
    var users = (invitations.invitedAsUsers || []).length;
    var guests = (invitations.invitedAsGuests || []).length;
    var viaLink = (invitations.externalsViaLink || []).length;
    var failed = (invitations.failed || []).length;

    var text = "Talk-Raum angelegt";

    if (users + guests > 0) {
      text += " – " + (users + guests) + " Teilnehmer eingeladen";
      if (guests > 0) {
        text += " (davon " + guests + " als Gast)";
      }
    }

    // Kein Fehler: so konfiguriert. Diese Teilnehmer nutzen den Link im Text.
    if (viaLink > 0) {
      text += ", " + viaLink + " extern über den Link";
    }

    if (failed > 0) {
      text += ". " + failed + " Teilnehmer konnten nicht eingeladen werden";
    }

    return text + ".";
  }

  function notify(message, isError) {
    var notifications = Office.context.mailbox.item.notificationMessages;
    var text = truncate(message, MAX_NOTIFICATION_LENGTH);

    if (isError) {
      notifications.replaceAsync(NOTIFICATION_KEY, {
        type: Office.MailboxEnums.ItemNotificationMessageType.ErrorMessage,
        message: text,
      });
      return;
    }

    notifications.replaceAsync(NOTIFICATION_KEY, {
      type: Office.MailboxEnums.ItemNotificationMessageType.InformationalMessage,
      message: text,
      icon: "Icon.16x16",
      persistent: false,
    });
  }

  function truncate(value, maxLength) {
    var text = String(value);
    return text.length <= maxLength ? text : text.slice(0, maxLength - 1) + "…";
  }
})();
