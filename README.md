<div align="center">

<img src="docs/images/cover.png" alt="Gratis: the map Eorzea deserves" width="100%">

<br>

![Status: Stable](https://img.shields.io/badge/status-Dalamud%20stable-C9A24B)
![Dalamud API 15](https://img.shields.io/badge/Dalamud-API%2015-4C8BF5)
![License: AGPL-3.0](https://img.shields.io/badge/license-AGPL--3.0-lightgrey)
![Downloads](https://img.shields.io/endpoint?url=https://qzysathwfhebdai6xgauhz4q7m0mzmrf.lambda-url.us-east-1.on.aws/Gratis&label=Dalamud%20downloads&color=4C8BF5)

[Install](#install) · [Features](#features) · [Commands](#commands) · [Feedback and bugs](#feedback-and-bugs) · [Credits](#credits)

</div>

<br>

Gratis reimagines the XIV map with a focus on customization, QoL tweaks across the board, a powerful search palette and an integration of the quest log.

## Install

Gratis is in the official Dalamud plugin repository, so there is nothing to opt in to.

1. In game, open `/xlplugins`, search for Gratis and install it.
2. If you run another map replacement plugin, disable it so the two do not fight over the map.

Updates arrive through the normal plugin installer. If you installed Gratis while it was in the testing channel, you do not need to do anything - you can untick **Get plugin testing builds** in `/xlsettings`, Experimental, if no other plugin needs it.

Open the map with `/gratis map` or your usual map key. The Quest Log button is at the top right of the map.

## Features

- **Search:** find any zone, aetheryte, quest, marker or NPC. Results show the distance, whether you are attuned and what the teleport costs. No longer are you expected to know where everything is from the get-go.
- **Browse:** no particular location in mind? Browse through the entirety of XIV by expansion, zone and quest.
- **A modernised, standardised UI:** optimised for ease of access and built to be endlessly resizable with responsive scaling. Grab any edge of the map to move it and any corner to resize it, or hold Shift and drag.
- **Remembers your view:** each zone keeps its own view, and small areas and raid arenas fit automatically. Dragging the map no longer interrupts following your character - a short delay and it springs back. Maps update on zone change so you aren't left in an old map after a teleport.
- **Markers:** quests, FATEs, flags, aetherytes and your party are always shown, along with pets and striking dummies. Lenses allow you to build presets for gathering, raiding, questing and more without cluttering your map. In Gratis mode, opt in to A, B, S and SS hunt colours for dots already shown by Enemy markers.
- **Quest Log:** browse Accepted, Completed and Available quests beside the map, with details and rewards. Click a quest marker on the map to open it in the log. It can replace the game's Journal - inspired by World of Warcraft.
- **FATEs:** the FATE button lists every FATE on your map with its level, progress, time left and distance - click one to find it. EXP-bonus FATEs carry a gold + on the map, and the Shared FATE button shows your Shared FATE progress.
- **Travel:** see whether an aetheryte is attuned and what the trip costs. Gratis starts the teleport but never moves your character. Wayfinding a quest will suggest the nearest aetheryte automatically.
- **Settings:** simple toggles, five window presets, colour presets, a circular map, and a Classic look if you prefer the old one. Every single element of the map can be tuned to your liking.

<br>

<img src="docs/images/icons.png" alt="Flag and instance-link markers with a hover card, in the Gratis icon set" width="100%">

## Sharing a location

1. Right-click your flag and choose **Copy flag link**, or right-click anywhere on the map and choose **Flag here and copy link**. You can also hover a pin and choose **Set flag here**, then type `<flag>` yourself.
2. Paste into chat and press Enter. The game turns `<flag>` into a clickable map link, with the place name and coordinates, that puts the location on the map of anyone who clicks it.

Gratis never sends chat for you, so the last step is always yours.

- `/gratis link` prints a clickable link to the spot under your cursor (or to you) in your own chat and copies it as text.
- **Copy share code** on a pin copies a code that other Gratis users can paste over the map to import it.

## Commands

| Command | What it does |
| --- | --- |
| `/gratis` | Open settings |
| `/gratis map` | Open or close the map |
| `/gratis journal` | Open or close the Quest Log |
| `/gratis whatsnew` | Show what changed in the latest update |
| `/gratis link` | Print a clickable map link to the spot under your cursor (or to you) and copy it |
| `/gratis lens cycle` | Switch to the next lens |
| `/gratis perf` | Time Gratis's own drawing while the map is open, to share if it feels slow |
| `/gratis report` | Save a report to attach to a bug report (no character names) |

## Roadmap

- **Aethernet:** A complete rework of the aethernet selector map UI to bring it in-line with Gratis.
- **Custom Map Artwork:** Replace splash imagery with your own artwork in the search palette.
- **Accepting Suggestions:** I want to hear from you! This plugin is built for the community. Have an idea? Suggest using the speech icon in the bottom left of the map.

<br>


https://github.com/user-attachments/assets/7c1cd5d7-6b8c-4117-a95a-717118950f92



## Feedback and bugs

Gratis is in the stable channel but still working towards 1.0, so you may hit the odd rough edge.

- **Found a bug?** Run `/gratis report`, then open an issue or message me with the saved file and what you saw.
- **Quick message:** use the speech-bubble button in the bottom-left of the map. Nothing is sent until you press Send, and only your message and the Gratis version go. Tick "Include a diagnostic report" to add the same report as `/gratis report` (no character name or chat). You can turn the button off under Settings > Feedback button.

## Credits

- [Mappy](https://github.com/harbingerftw/Mappy), by MidoriKami (original author) and harbingerftw (maintainer of the
  fork this is based on, version 3.2.0.0). The map window, marker handling and plugin structure come from their work.
- KamiLib and MappyLib, by MidoriKami and contributors. The parts Gratis needs are copied into its own source with their licence kept.
- [Geist](https://github.com/vercel/geist-font) by Vercel (SIL Open Font License), Noto Sans CJK by Adobe and Google (SIL Open Font License, preview harness only), [Lucide](https://lucide.dev) icons
  by Lucide Contributors (ISC) and [Phosphor](https://phosphoricons.com) icons by Phosphor Icons (MIT).
- Dalamud (goatcorp), FFXIVClientStructs and Lumina, which Gratis is built against.

[NOTICE.md](NOTICE.md) has the full list, with licences and what is derived from what.

FINAL FANTASY XIV is a registered trademark of Square Enix. Gratis is a fan project and is not affiliated with
or endorsed by Square Enix. Screenshots contain game artwork copyright Square Enix.

Licensed under AGPL-3.0. See [LICENSE](LICENSE) and [NOTICE.md](NOTICE.md).
