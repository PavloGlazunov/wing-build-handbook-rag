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

After downloading: `dotnet run --project src/FpvBuildAdvisor.Cli -- ingest --vision-all`.
