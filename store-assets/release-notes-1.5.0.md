# Release notes — 1.5.0 (versionCode 7)

Production on Play is **1.4.0 / versionCode 5**; 1.4.1 (versionCode 6) never reached it, so these
notes cover what users of 1.4.0 will notice. Play allows 500 characters per language;
`release-notes/1.5.0.txt` holds both blocks in the form Play Console accepts for pasting.

---

## en-US (410 / 500)

```
CoreChoice now speaks Polish. The whole app — the test, your result, the advisors and every answer — follows your phone's language, or choose one yourself in Settings → Language.

Answers come back in the language you chose, whatever language you ask in. Your options keep exactly the words you gave them.

Dates, plurals and the personality test's fifty statements read naturally in Polish, not word for word.
```

## pl-PL (428 / 500)

```
CoreChoice mówi teraz po polsku. Cała aplikacja — test, twój wynik, doradcy i każda odpowiedź — działa w języku telefonu, a w Ustawieniach → Język możesz wybrać inny.

Odpowiedzi dostajesz w wybranym języku, niezależnie od tego, w jakim pytasz. Twoje opcje zostają dokładnie w takich słowach, w jakich je zapisujesz.

Daty, liczby i pięćdziesiąt stwierdzeń testu brzmią po polsku naturalnie, a nie jak tłumaczenie słowo w słowo.
```

---

## What changed, for your own reference

**The app** speaks English and Polish. It follows the phone's language unless Settings → Language
says otherwise (System / English / Polski); switching rebuilds the screens on the spot, no restart,
and nothing in progress is lost. Everything is translated: every screen, dialog and error, the fifty
IPIP statements, trait names and result texts, the waiting lines, dates (24-hour clock in Polish),
and Polish plurals (1 analiza, 2 analizy, 5 analiz). Voice dictation listens in the app's language
when it differs from the phone's.

**The server** takes an optional `language` on frame, decisions and revise, and tells the model to
write every user-facing field in it, whatever language the question was in, while keeping the
person's own option labels exactly as written. Personas have Polish names and descriptions via
`GET /api/personas?lang=pl`. A request without `language` behaves exactly as before, so 1.4.0 keeps
working unchanged.

## Before uploading

**Deploy the server first.** 1.5.0 against today's production server still works, but its answers
come back in English and the persona descriptions stay English (the app puts the Polish persona
names right on its own). The server change is on branch `feat/polish-language` and goes live only
when that branch is merged into `main`.
