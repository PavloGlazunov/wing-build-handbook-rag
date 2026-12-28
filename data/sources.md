# Corpus sources

The manufacturer PDFs are not in git (`data/**/*.pdf` is ignored: they are the vendors' documents). To rebuild the
corpus, download each file into the folder shown; the folder name is the catalog id.

| Folder under `data/datasheets/` | File | Download URL |
|---|---|---|
| `matek-f405-wte` | `F405-WTE_Manual.pdf` | |
| `matek-m10-q-5883` | `Matek M10Q-5883 GPS Module with Compass.pdf` | |
| `betafpv-superd-elrs-diversity-receiver-915mhz` | `SuperD ELRS diversity RX - User Manual.pdf` | |
| `bayckrc-900-2400-m-gemini-rx` | `5377_-_bayckrc_dual_band_gemini_rx_v1-______.pdf` | |
| `akk-ultra-long-range-5-8-g-3-w-80-ch` | `akk_ultra_long_range_3w_49g_low_band_vtx_manual.pdf` | |
| `rush-fpv-max-solo-5-8-g-2-5-w-48-ch` | `Rush_MaxSolo2_5W_5_8G.pdf` | |

| Under `data/guides/` | File | Download URL |
|---|---|---|
| | `INAV_Fixed_Wing_Setup_Guide.pdf` | |
| | `Модифікація RX під нестандартні-кастомі частоти .pdf` | |
| | `mission-presets.md` | in git (own document) |
| | `propulsion-sizing.md` | in git (own document) |
| | `airframe-design-basics.md` | in git (own document) |

After downloading: `dotnet run --project src/WingBuildHandbook.Cli -- ingest --vision-all`.

## iNav targets

`target.h` and `target.c` of each board listed in `data/targets/targets.json` come from the iNav repository
(https://github.com/iNavFlight/inav, `src/main/target/<TARGET>/`), pinned to the tag in the `inavTag` field of that file. They are GPL-3, so they
are not in git (`data/targets/*/` is ignored). `.\scripts\fetch-inav-targets.ps1` downloads them; `check-targets` compares them with the catalog pinouts.

| Catalog id | iNav target | Source |
|---|---|---|
| `matek-f405-wte` | `MATEKF405TE` | https://github.com/iNavFlight/inav/tree/9.1.0/src/main/target/MATEKF405TE |

## Catalog entries written from vendor pages

These catalog files were written by hand from the vendor pages below (nothing from memory; a field the page does not state is `null`).
They are not verified against the parts. The three Matek manuals are PDFs: to search them and get pinouts, download each file into
the folder shown and run `ingest --vision-all` and `extract-pinouts`.

| Catalog id | Source | Datasheet folder and file |
|---|---|---|
| `matek-h743-wlite` | http://www.mateksys.com/downloads/Manual/H743-WLITE_Manual.pdf | `data/datasheets/matek-h743-wlite/H743-WLITE_Manual.pdf` |
| `matek-f405-vtol` | https://www.mateksys.com/downloads/Manual/F405-VTOL_Manual.pdf | `data/datasheets/matek-f405-vtol/F405-VTOL_Manual.pdf` |
| `matek-f405-wmo` | https://www.mateksys.com/downloads/Manual/F405-WMO_Manual.pdf | `data/datasheets/matek-f405-wmo/F405-WMO_Manual.pdf` |
| `radiomaster-rp3-v2` | https://radiomasterrc.com/products/rp3-expresslrs-2-4ghz-nano-receiver | |
| `betafpv-elrs-nano-915mhz` | https://betafpv.com/products/elrs-nano-receiver | |
| `walksnail-avatar-hd-pro-kit` | https://www.caddxfpv.com/products/walksnail-avatar-hd-pro-kit | |
| `hdzero-freestyle-v2` | https://docs.hd-zero.com/freestyle-v2 | |
| `sunnysky-x2216-880kv` | https://sunnyskyusa.com/products/sunnysky-x2216 | |
