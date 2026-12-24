# Sprite Sheet Prompt Libraries

Reusable prompt references for generating, expanding, and refining DeskDancer character pack animations with the matte reference-locked pipeline.

- [Sprite sheet image generation consistency guide](image-generation-consistency.md) — root causes of recent sheet regressions, mandatory reference-chaining workflow, and before-vs-after acceptance gate.
- [Pokémon `drag` & `fall` animation audit & prompts (12f)](pokemon-drag-fall-prompts.md) — post-`v1.6.4` audit of missing `drag` and `fall` states (14 required new clips across the 8 Pokémon packs), Drive folder layout, airborne loop rules, and full `12f` prompt sets (`Sheet A–C`).
- [Pokémon animation expansion & detail prompts (8f / 12f)](pokemon-animation-upgrades.md) — frame-count audit, multi-sheet chaining workflow (`Sheet A → B → C`), matte style-lock header, and full `8f`/`12f` prompt sets for Snorlax, Eevee, Bulbasaur, Pikachu, Squirtle, Charmander, Alolan Vulpix, and Spring Deerling *(the `12f`/`16f` signature-move upgrades shipped in `v1.6.4`)*.

See [../CHARACTERS.md](../CHARACTERS.md) for pack conventions, placement modes, and animation review notes, and [../../tools/build_move_clip.py](../../tools/build_move_clip.py) for converting chroma-keyed 2×2 sprite sheets into lossless animated `.webp` clips.
