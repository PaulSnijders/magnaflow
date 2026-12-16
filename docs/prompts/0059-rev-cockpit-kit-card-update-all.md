---
cmd: 0059-cmd-cockpit-kit-card-update-all.md
reviewed: 2026-12-16
verdict: good
browser: done
---

### TL;DR
0059 is goed. De cockpit-overzichtspagina heeft nu een kaart "Spec kit" met per project de kit-versie en een knop **Update all**.
Te doen: op paul-o `cockpit.new_project.spec_kit` instellen, anders weet de kaart niet wat de nieuwste versie is en markeert hij niets als verouderd.

### Wat is aangepast
Onder de projectentabel staat per project de geïnstalleerde kit-versie en de laatste `kit-update`. **Update all** zet die actie klaar in elk project waar dat kan, en zegt van de rest waarom niet.

**Zelf zien:** open http://paul-o.tail2ffbff.ts.net:5210/index.html en scrol naar SPEC KIT: 9 projecten, van 1.4 (Triferto, tips, the-thing) tot 1.6 (Magnaflow, wozzol, veelwoordjes), allemaal met "no kit-update action", en **Update all** uitgeschakeld ("no project can be requested").

### Let op
- **Geen "nieuwste versie" op de live cockpit.** `GET /api/kit` geeft `"latest": null`, omdat `cockpit.new_project.spec_kit` niet is ingesteld in `/home/pauls/.config/magnaflow/magnaflow.yml`. Zet daar `spec_kit: /home/pauls/git/magnaflow/tools/mf-spec/spec-kit`; dat zet ook het kopiëren van de kit bij Add project aan.
- **Tot de branch-release** toont de kaart dan 1.8 (de checkout staat op branche-1), terwijl `kit-update` de zip van `main` haalt (1.7). Eerst releasen, dan pas Update all.
- **Update all niet echt aangeroepen** op de live cockpit (schrijfactie op echte projecten). De integratietests dekken het: 49 Kit- en Actions-tests groen.

### Eenvoud
In orde: één gedeelde request-helper voor de Run-knop en Update all, en de kaart hergebruikt de dialoog en stijl van de release-kaart.

### Feedback
