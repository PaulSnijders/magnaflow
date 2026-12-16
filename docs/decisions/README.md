# Decisions — why it became this way

<!-- Shipped by the spec kit. Read this before adding a file here. -->

One choice and the weighing underneath it: what the situation was, which
options were on the table, what they were measured against, what was
chosen.

**The bar is high; most work has no decision.** Write one only for a
choice someone will want the reasoning for in six months: hard to
reverse, later work leans on it, or it looks wrong without the why — a
data model, a pricing rule, a dependency, the direction of a whole
tool, a deliberate "we looked and did nothing". The details settled
while shaping a cmd — a label, a default, a flag, a layout, which of
two equivalent ways — are not decisions: they are explained in the cmd,
and what the implementer settled goes in its rst. When in doubt, no
record.

- Filename: `NNNN-slug.md`. Read the next number off disk (highest
  present + 1, never from memory); slug of 2–5 words naming the *choice*.
  No subfolders — use `topic:` in the frontmatter for retrieval.
- **Edit while it is fresh, supersede once it has history.** Changed
  your mind before much leans on the choice? Edit the decision in place
  and let it say what holds now; git keeps the old text. Write a
  successor only when the old choice has carried real work for a while
  (weeks, shipped code, other records building on it) and the reversal
  is itself worth reading: `supersedes: NNNN-slug.md` in the new file;
  in the old one flip `status:` to `superseded` and add one pointer line
  under its title. When a successor replaces only part, the old one
  keeps `status: accepted` and gets the pointer line.
- Cited, not copied: the owning concept or page spec carries one line —
  `Why: decisions/0012-invoice-rounding.md` — and never repeats the
  argument. The decision never restates the current truth; that is the
  spec's job.
- Frontmatter: `date`, `topic` (comma separated), `status: accepted |
  superseded`, optional `supersedes`. Then `# NNNN — <title>` and four
  sections: **Situation**, **Options** (only the ones genuinely on the
  table), **Measurement** (what decided it), **Choice**.
- **One choice, a few hundred words.** Past ~1,000 you are writing a
  design or an investigation. A design belongs in the specs (spec ahead
  of code is a work order); several independent choices are several
  decisions, or are small enough to live in the cmd.
- **An investigation is not a decision.** The research that led to a
  choice — measurements, comparisons, a spike — stays where it was done:
  the cmd's `rst` report, or `docs/context/` when it is material from
  outside. The decision cites it under Measurement and keeps only the
  figures that decided it.

This folder may stay empty forever; `ls` is the index.
