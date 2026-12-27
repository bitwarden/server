# bump-rust-sdk evals

Behavior test cases for the `bump-rust-sdk` skill, in the `skill-creator` schema.

`evals.json` holds seven cases covering the skill's substantive decisions: the NPM→git-SHA mapping, resisting the deprecated run-number method, the MSRV/toolchain bump, targeted `cargo update -p`, a breaking change in the generated bindings, a release that is too old for the Seeder, and a changed JSON type that the bindings do not show. Each case's `expectations` are the pass criteria.

Run with `/skill-creator:skill-creator` in Benchmark mode (with-skill vs. without-skill).
