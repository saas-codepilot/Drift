# Catalogue review against the reference video

Reference: Dubai sunrise, 4K, a slow continuous push-in, hazy pastel light (see `REFERENCE_VIDEO_REPORT.txt` supplied by the owner; the reference video itself was not available to this project).

**How the verdicts were made.** Each clip's verdict combines (1) the CI measurements of camera speed, cuts, codec and frame rate (`catalog.quality.json`) and (2) a visual look at real frames from the file (contact sheets in `tools/review/out`, thumbnails in `Library/thumbs`). Movement numbers did not decide alone: they were used as evidence, and a clip was not rejected for slightly higher movement if it looked calm and beautiful.
**Limits of the visual check.** On the contact sheets the first four frames of most clips were the same picture (the seek landed on one keyframe), so what was really seen is each clip's first frame and its end frame (where title cards and credits appear), and for a few clips five different frames. Nobody watched the clips end to end. Speed is not compared numerically with the reference: its report states that its 30-second sample interval is not comparable.

**Approved 17, Review 21, Rejected 12** (total 50). Rejected clips are hidden in the app unless you tick 'Show clips not recommended'. Nothing was slowed down or edited.

| # | Verdict | Clip | Category | Camera speed %/s | Cuts | Codec | fps | Size | Length | Reason |
|---|---|---|---|---|---|---|---|---|---|---|
| 1 | Approved | 6k Newport RI, Historic District Drone | Cityscapes | 2.93 | 0 | vp9 | 30.0 | 3840x2158 | 384 s | Golden-hour light over trees and a road, 4K, long (384 s); credits at the end are trimmed. Seen: first and end frames. |
| 2 | Approved | Aerial views of Downtown Manhattan, New York City, USA in the morning including Freedom Tower, One World Trade, Manhattan Skyline | Cityscapes | 1.23 | 0 | vp9 | 23.98 | 3840x2160 | 287 s | Hazy morning skyline, the closest match to the reference's atmosphere; music credits at the end are trimmed. Seen: first and end frames. |
| 3 | Approved | Lido Island Newport Beach California by Don Ramey Logan | Cityscapes | 0.78 | 0 | ? | ? | 3840x2160 | 202 s | Calm waterfront, 4K, very steady; the signature end card is trimmed. Seen: first and end frames. |
| 4 | Approved | Stanley Hong Kong Drone 2020 | Cityscapes | 1.35 | 0 | ? | ? | 4096x2160 | 29 s | Calm coastal town and bay, 4096x2160, steady slow drift; short (29 s) but clean. Seen: first and end frames. |
| 5 | Approved | NEOWISE from the International space station | Earth from Space | 0.01 | 0 | vp8 | 24.0 | 1920x1080 | 235 s | Calm Earth limb with the comet, 1080p, almost no camera movement; dark but atmospheric. Seen: first frame. |
| 6 | Approved | Ultra High Definition (4K) View of Planet Earth | Earth from Space | 1.66 | 0 | vp9 | 23.98 | 3840x2160 | 97 s | Slow orbital view of cloud and ocean in 4K; the NASA end card is trimmed. Seen: first and end frames. |
| 7 | Approved | Fall foliage colors in Virginia - 4k Drone view | Forests & Nature | 1.04 | 0 | vp9 | 23.98 | 3840x2160 | 528 s | Misty autumn forest with soft haze, like the reference's atmosphere, 4K, long (528 s). Seen: first and end frames. |
| 8 | Approved | The Slufter from above | Forests & Nature | 0.69 | 0 | vp8 | 29.97 | 3840x2160 | 227 s | Slow, steady view over a tidal valley, 4K, long (227 s). Seen: first frame. |
| 9 | Approved | Eglwys Llangwyfan, Ynys Cribinau, Ynys Môn, Anglesey, Cymru (Wales) 2 | Islands | 1.99 | 1 | av1 | 23.98 | 3840x2160 | 192 s | Serene church on a tiny island, 4K; the one measured 'cut' is the closing fade. Seen: first and end frames. |
| 10 | Approved | Ynys Aberteifi (recently translate to Cardigan Island), Y Ferwig, Ceredigion, Cymru - Wales - 01 | Islands | 1.4 | 0 | ? | ? | 3840x2160 | 351 s | Calm headland over a still sea, 4K, long (351 s), slow; overcast light. Seen: first frame. |
| 11 | Approved | Drone footage from Matka Canyon, Skopje, Macedonia. | Landscapes | 0.56 | 0 | vp8 | 47.95 | 1920x1080 | 342 s | Calm green canyon slopes, steady, long (342 s), 1080p. Seen: first and end frames. |
| 12 | Approved | Eglwys a phentref Llanarmon yn Ial - Church and village, Cymru (Wales) | Landscapes | 1.7 | 0 | vp9 | 29.97 | 3840x2160 | 100 s | Calm village and hills, 4K, steady. Seen: first frame. |
| 13 | Approved | Pine Island Bay, Antarctica | Landscapes | 1.15 | 0 | vp9 | 23.98 | 3840x2160 | 192 s | Slow flight over glacier ice, 4K, long (192 s). Seen: first and end frames. |
| 14 | Approved | Piz Surgonda, aerial video | Mountains | 0.73 | 0 | ? | ? | 1920x1080 | 92 s | Wide snowy mountain panorama, very slow, clean 1080p. Seen: first and end frames. |
| 15 | Approved | Aerial view of sand beach. Top view sea waves. Drone footage | Oceans & Coastlines | 0.81 | 0 | vp9 | 29.97 | 1920x1080 | 56 s | Top-down waves on a sand beach, calm and colourful, clean 1080p. Seen: five frames. |
| 16 | Approved | Drone Flight- Cape Kiwanda, Pacific City, Oregon | Oceans & Coastlines | 1.05 | 0 | vp9 | 29.97 | 3840x2160 | 130 s | Soft, calm coast with sea stack, pastel light, 4K; the credits card is trimmed. Seen: first and end frames. |
| 17 | Approved | Aerial view of a green sea turtle (Chelonia mydas) swimming in the reef at Lady Musgrave Island, Queensland, Australia | Underwater | 2.91 | 0 | vp9 | 29.97 | 3840x2160 | 64 s | Slow top-down glide over a turquoise reef, 4K. Seen: five frames. |
| 18 | Review | Aerial views at night of Cork Container Terminal (CCT) in Ringaskiddy, County Cork, Ireland | Cityscapes | 1.9 | 0 | vp9 | 25.0 | 3840x2160 | 89 s | Steady 4K night footage but an industrial subject (cranes, trucks), not scenery. Seen: first and end frames. |
| 19 | Review | Aerial views over Brisbane, Queensland, Australia | Cityscapes | 1.37 | 2 | vp9 | 29.97 | 3840x2160 | 66 s | Beautiful golden-hour river, but it cuts between shots and a music credit is burned in near the end (trimmed, check the cuts). Seen: first and end frames. |
| 20 | Review | Night view of Chicago | Cityscapes | 0.01 | 0 | ? | ? | 1920x1080 | 20 s | Black-and-white night view, short (20 s); calm but not the natural-colour look. Seen: thumbnail only. |
| 21 | Review | Molalla River in autumn (45228879031) | Forests & Nature | 0.6 | 0 | vp9 | 29.97 | 1920x1080 | 22 s | Soft, calm riverside in autumn but only 22 s. Seen: five frames. |
| 22 | Review | Aerial imagery of Sommarøy and surrounding islands, Norway | Islands | 3.75 | 0 | vp9 | 25.0 | 3840x2160 | 220 s | Snowy mountain and fjord in flat grey light, 4K; movement moderate. Seen: first and end frames. |
| 23 | Review | Aerial imagery of Sommarøy, Sommarøy Bridge and surrounding islands, Norway | Islands | 4.99 | 0 | vp9 | 25.0 | 3840x2160 | 259 s | Lighthouse rock in the surf, nice but moderately fast; end credits trimmed. Seen: first and end frames. |
| 24 | Review | Aerial views of vineyards in Autumn in the Alsace wine region of France | Landscapes | 1.56 | 1 | ? | ? | 3840x2160 | 224 s | Saturated autumn vineyard rows, low and close, a cut was found. Seen: first and end frames. |
| 25 | Review | Landwasserviadukt, aerial video | Landscapes | 4.45 | 0 | vp8 | ? | 3840x2160 | 170 s | Famous viaduct and train, 4K, beautiful but with sections of fast movement. Seen: first frame. |
| 26 | Review | Monte Brè, aerial recording | Landscapes | 3.5 | 0 | vp8 | 25.0 | 1920x1080 | 155 s | Hillside villa and lake, 1080p, moderate movement. Seen: first and end frames. |
| 27 | Review | Motta Vallac, aerial video | Landscapes | 5.47 | 0 | vp8 | 29.97 | 3840x2160 | 99 s | Valley and lake, 4K, moderately fast. Seen: first and end frames. |
| 28 | Review | Wineyards at Zaječí | Landscapes | 2.2 | 0 | vp9 | 29.97 | 1920x1080 | 22 s | Pretty hilltop tower and sky, but only 22 s with a fast section. Seen: first and end frames. |
| 29 | Review | Aerial views of the Swiss Alps | Mountains | 4.99 | 0 | vp9 | 29.97 | 3840x2160 | 142 s | Close rock spires, 4K, moves faster than the reference. Seen: first frame. |
| 30 | Review | Piz Campagnung, aerial video | Mountains | 3.52 | 0 | vp8 | 25.0 | 1920x1080 | 130 s | Snowy peak, 1080p, moderate drift; end shot differs. Seen: first and end frames. |
| 31 | Review | Piz Neir, aerial video 4k | Mountains | 6.5 | 0 | vp8 | 29.97 | 3840x2160 | 137 s | Wide Alpine view that moves noticeably faster than the reference. Seen: first and end frames. |
| 32 | Review | Test area of WSL Institute for Snow and Avalanche Research SLF, Weissfluhjoch, aerial video | Mountains | 2.93 | 0 | vp8 | 25.0 | 1920x1080 | 82 s | Plain snow field with ski equipment, 1080p; slow but not scenic. Seen: first and end frames. |
| 33 | Review | Älplihorn (Albula Range), aerial video | Mountains | 4.83 | 0 | vp8 | 29.97 | 1920x1080 | 75 s | Alpine ridge, 1080p, moderately fast. Seen: first and end frames. |
| 34 | Review | Doringbaai Lighthouse | Oceans & Coastlines | 1.21 | 1 | vp8 | 59.94 | 1920x1080 | 147 s | Very warm, over-exposed sunrise glare on a lighthouse; one cut to a second shot. Seen: first and end frames. |
| 35 | Review | Galveston Beach Seawall and Pleasure Pier 4k Drone Video Summer 2021 | Oceans & Coastlines | 5.88 | 0 | vp9 | 23.98 | 3840x2160 | 109 s | Bright midday beach and pier, 4K, fairly busy; pleasant but not atmospheric. Seen: first frame. |
| 36 | Review | Ocean Shores, WA drone footage, 2024 | Oceans & Coastlines | 3.02 | 0 | vp9 | 30.0 | 3840x2160 | 245 s | Top-down surf on grey sand, 4K, a little busy; end trimmed. Seen: first frame. |
| 37 | Review | 007 Volcano eruption of Litli-Hrútur in Iceland in 2023 Video by Giles Laurent | Other Aerial Views | 3.43 | 0 | vp9 | 29.97 | 3840x2160 | 24 s | Striking lava crater, 4K, but only 24 s and lively, not peaceful. Seen: five frames. |
| 38 | Review | Aerial view of a blacktip reef shark (Carcharhinus melanopterus) at Lady Musgrave Island, Queensland, Australia | Underwater | 7.01 | 0 | vp9 | 29.97 | 3840x2160 | 21 s | Camera steady over clear shallows, 4K, but only 21 s; the measured speed is ripples, not the camera. Seen: first and end frames. |
| 39 | Rejected | Aerial views of a car driving in snow through a forest | Forests & Nature | 7.43 | 15 | vp9 | 29.97 | 3840x2160 | 52 s | A car chase through a forest with 15 cuts. Seen: first frame. |
| 40 | Rejected | Aurora borealis timelapse | Forests & Nature | 0.31 | 0 | vp8 | 30.0 | 1920x1080 | 128 s | Time-lapse with a credits card at the end. Seen: first and end frames. |
| 41 | Rejected | Aerial views of green sea turtle (Chelonia mydas) tracks in the sand at Lady Musgrave Island, Queensland, Australia | Islands | 9.04 | 0 | vp9 | 29.97 | 3840x2160 | 209 s | Camera moves too fast over the beach (9% of the frame width per second). Seen: first and end frames. |
| 42 | Rejected | WALLIS ET FUTUNA - 16 ans après | Islands | 5.77 | 3 | vp9 | 23.98 | 1920x1080 | 308 s | An edited travel film with hard cuts (3 found), not one continuous shot. Seen: first frame. |
| 43 | Rejected | Drone video above Yakima River Canyon (36963708885) | Landscapes | 3.15 | 3 | vp9 | 29.97 | 1920x1080 | 35 s | Short (35 s), 3 hard cuts, busy car park below. Seen: first frame. |
| 44 | Rejected | Aerial views of Mohawk Lake, Breckenridge, Colorado, United States of America | Mountains | 5.58 | 4 | vp9 | 25.0 | 3840x2160 | 55 s | Four hard cuts between different shots. Seen: first and end frames. |
| 45 | Rejected | Büelenhorn (Monstein), aerial video | Mountains | 10.33 | 0 | vp8 | 29.97 | 1916x1080 | 56 s | Fast movement (10% of the frame width per second). Seen: first and end frames. |
| 46 | Rejected | Mount Bromo HD Timelapse Movie by Justin Ng | Mountains | 0.73 | 1 | vp9 | 24.0 | 1920x1080 | 221 s | Time-lapse (excluded by your brief); a website card is burned into the end. Seen: first and end frames. |
| 47 | Rejected | Muchetta, aerial video | Mountains | 7.72 | 0 | vp8 | 29.97 | 1916x1080 | 49 s | Fast movement (7.7%/s). Seen: first and end frames. |
| 48 | Rejected | Aerial views of Windang Island and Lake Illawarra entrance, NSW, Australia | Oceans & Coastlines | 4.68 | 5 | ? | ? | 3840x2160 | 94 s | Several different shots joined by hard cuts (5 found). Seen: first and end frames. |
| 49 | Rejected | Destination Oregon Coast - Perfect For Cinematic Drones | Oceans & Coastlines | 1.93 | 1 | vp9 | 29.97 | 3840x2160 | 191 s | FPV-style flight close to cliffs with motion blur, ends with a promotional card; action-style. Seen: first and end frames. |
| 50 | Rejected | Flight Over a Rectangular Iceberg in the Antarctic | Other Aerial Views | 0.01 | 0 | vp8 | 29.97 | 1920x1080 | 88 s | A date and time stamp is burned into the bottom of the picture (2018-10-16 ...); it cannot be trimmed away. Seen: five frames. |

## Added after the review above
| Verdict (measured only) | Clip | Category | Camera speed %/s | Cuts | Codec | fps | Size | Length | Note |
|---|---|---|---|---|---|---|---|---|---|
| Review | ISS 4K Crew Earth Observations | Earth from Space | 0.54 | 1 | vp9 | 23.98 | 3840x2160 | 67 s | Public domain (NASA). Clean first frames (curved horizon, cloud and desert terrain); the NASA end card is trimmed (8 s). CI found one cut in the sampled parts, so it stays Review until someone watches it through. Not visually approved. |

## Catalogue expansion: 17 new verified clips (base 67bdf43)

**Shortfall against the 25-30 target: 17 added.** Deserts remain empty: the only desert candidates were handheld or ground-level (Wadi Rum, Atacama). Space still has only the ISS clip plus two earlier entries; no new clean 4K footage was found. Genuinely cinematic underwater video is still missing (the two dolphin clips are aerial views of the sea, so they sit in Oceans & Coastlines). Pexels, Pixabay and Mixkit were not used (licences do not allow redistribution, or no verified direct download).

**Selection funnel:** two discovery passes over Wikimedia Commons (about 80 queries; filter: 1080p or better, allowed licence, at most 700 MB, at least 15 s) gave roughly 640 title-level candidates. 58 were shortlisted and rendered as real-frame contact sheets. 22 were added, then 5 dropped (3 after seeing trimmed frames, 2 after CI measurement). Result: **17 new clips, 41 shortlisted clips rejected.**

Why they were rejected (seen on frames unless marked CI):
- Burned-in text, credits, labels or watermarks: Peninsula State Park (telemetry), Northern Mariana (watermark), Llyn Crafnant, Cadair Idris (map labels), Piz Linard (labelled panorama near the end), Piz Cavardiras, Duncan Knob, Las Vegas (music credit), Wellington Point, Mistail.
- Baked-in letterbox bars: Port Campbell, Great Ocean Road, Pointe du Hoc.
- Montages, hard cuts or ground-level mixes: St Andrews Beach (7 cuts, CI), Spiez, Minneapolis, Sydney Circular Quay, Arona, SW Australia compilation, Fronalpstock (finger on lens), Oregon Backpacking, Sequim.
- Too fast, blurred or black and white: Schin Gorge/Solis (9.4%/s, CI), Breckenridge, Manhattan, Contra Dam, Fort Bragg (haze).
- Time-lapse or day/night transition: Chicago Day and Night.
- Subject too small or dull: humpback, sea lion and Barrack Point clips, Lake Batyo Catyo, Mallorca (tilted horizon).
- Other: penguin colonies, Grytviken, Madeira street night, Atacama street level, Wadi Rum (handheld), Charlotte By Night, Lithium Ponds (frame server error).

| Clip | Category | Status | Resolution | Length | Size | Licence | Author | Codec |
|---|---|---|---|---|---|---|---|---|
| Cape Neddick Nubble Lighthouse, Maine | Oceans & Coastlines | Approved | 3840x2026 | 134 s | 303 MB | CC BY 3.0 | Dave Halter | vp9 |
| Bells Beach from Above | Oceans & Coastlines | Approved | 3840x2160 | 185 s | 323 MB | CC BY 3.0 | @shananphotos | vp9 |
| Warilla Beach, New South Wales | Oceans & Coastlines | Review | 3840x2160 | 116 s | 283 MB | CC BY 3.0 | WalkingKooka | vp9 |
| Chat Mami Beach, Tunisia | Oceans & Coastlines | Approved | 3840x2160 | 112 s | 235 MB | CC BY 3.0 | Mohammad Usaid Abbasi | vp9 |
| Barmouth Estuary, Wales | Oceans & Coastlines | Approved | 3840x2160 | 335 s | 273 MB | CC BY-SA 4.0 | Llywelyn2000 | av1 |
| Mwnt Headland, Wales | Oceans & Coastlines | Approved | 3840x2160 | 232 s | 587 MB | CC BY-SA 4.0 | Llywelyn2000 | vp9 |
| Ocean Shores, Washington | Oceans & Coastlines | Approved | 3840x1920 | 237 s | 407 MB | CC BY 3.0 | G33K L7’D Productions | vp9 |
| Spinner Dolphins from Above | Oceans & Coastlines | Approved | 3840x2160 | 32 s | 185 MB | CC BY-SA 4.0 | Giles Laurent | av1 |
| Bottlenose Dolphins, Sydney | Oceans & Coastlines | Review | 3840x2160 | 46 s | 95 MB | CC BY 3.0 | Adam Fish | vp9 |
| Turquoise Islands and Coastal Town | Islands | Approved | 3840x2160 | 88 s | 210 MB | Public domain | Category:Government of the United States | av1 |
| Llyn Cwmorthin, Snowdonia | Mountains | Approved | 3840x2160 | 119 s | 170 MB | CC BY-SA 4.0 | Llywelyn2000 | av1 |
| Lofoten in Winter | Mountains | Approved | 3840x1900 | 253 s | 359 MB | CC BY 3.0 | Danny Rest | vp9 |
| The Burren, Ireland | Landscapes | Review | 3840x2160 | 232 s | 391 MB | CC BY 3.0 | DJJ Adventure | n/a |
| White Mountains, New Hampshire | Forests & Nature | Approved | 3840x2160 | 210 s | 437 MB | CC BY 3.0 | Sustainable Living | vp9 |
| Maine in Autumn | Forests & Nature | Approved | 3840x2160 | 129 s | 251 MB | CC BY 3.0 | Jeff Folger (Jeff Foliage) | vp9 |
| Rhaeadr Ewynnol, Wales | Forests & Nature | Approved | 3840x2160 | 130 s | 493 MB | CC BY-SA 4.0 | Llywelyn2000 | av1 |
| Hong Kong Island at Night | Cityscapes | Approved | 4096x2160 | 52 s | 280 MB | CC BY 3.0 | Bert Brothers | vp9 |

Status is the visual verdict (Approved or Review). Five clips are AV1 in WebM (Barmouth, Spinner Dolphins, Turquoise Islands, Llyn Cwmorthin, Rhaeadr Ewynnol); WebView2 decodes AV1 in software, but this was **not tested on a real PC**. Only five contact-sheet frames per clip were seen, not full playback.
