# Live plugin

A small plugin that OptiScaler loads inside a game. It switches the upscaler, frame generation and stats overlay while the game runs, and adds the name of the anti-lag method to OptiScaler's overlay. The widget only places it together with OptiScaler, so never in a game where it finds anti-cheat.

## Licence

The plugin as a whole is **GPL-3.0** (see `LICENSE`). It contains:

- code ported from [decky-optiscaler](https://github.com/saboya/decky-optiscaler), BSD 3-Clause (see `LICENSE.decky-optiscaler`);
- in `optiscaler_ref/`, unchanged headers and source from [OptiScaler](https://github.com/optiscaler/OptiScaler) 0.9.5, GPL-3.0, from which `generated/` is made. `unordered_dense.h` there is by Martin Leitner-Ankerl, MIT.

The rest of the repository does not link to it and is MIT.
