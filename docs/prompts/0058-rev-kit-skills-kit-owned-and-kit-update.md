---
cmd: 0058-cmd-kit-skills-kit-owned-and-kit-update.md
reviewed: 2026-12-16
verdict: good
browser: none
---

### TL;DR
0058 is goed. De kit (1.8) overschrijft bij een update nu alle kit-skills, haalt eigen aanpassingen eerst via de git-historie naar `PROJECT.md`, en kan zonder vragen draaien als actie `kit-update`.
Pas na de branch-release werkt het echt: de actie haalt de zip van `main`.

### Wat is aangepast
De update-prompt kent nu een modus zonder vragen die eindigt met één commit en de samenvatting in de action-log. Adopt en update zetten de handmatige actie `kit-update` in elk MagnaFlow-project. Magnaflow zelf houdt zijn eigen architect, brainstorm en cc-review als own variant.

**Zelf zien:** `git log --format='%h %s' -- .claude/skills/cc-review/SKILL.md .claude/skills/architect/SKILL.md` in de projecten. klaas en wozzol2 tonen alleen `chore: update spec system` (wordt gewoon overschreven). magnaboard heeft één eigen commit (`d3f8333`, dev login), die verhuist naar `PROJECT.md`.

### Let op
- **triferto-forecast is het lastige geval.** Daar hebben cc-review en architect acht eigen commits (o.a. `11bb95fa`, `e42a4469`, `ae2a2e0a`), en de eigen skills night-review en morning-review leunen op het rev-formaat met Nederlandse verdict-waarden. Kijk bij de eerste update daar naar de samenvatting, of zet cc-review er tijdelijk als own variant.
- **Niet live nagegaan.** De proefrun in de rst deed de agent zelf, met de hand. Of een echte `kit-update` via de worker goed loopt, blijkt pas na de release.

### Eenvoud
In orde: alles zit in de tekst van `0002`, en de actie is een prompt van zes regels die alleen downloadt en naar `0002` verwijst.

### Feedback
