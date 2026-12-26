# Single-channel ChargeMaster USB reports

The Linux transport checks the USB port, enumeration, product strings, device node and HID descriptor. VID/PID 0000:0001 alone is ambiguous. The driver accepts catalog identifiers in the 57 identity reply. Offsets 16 and 17 give major and hundredths firmware components, followed by hardware revision. Code 100084 is ambiguous. A review is bound to the entire decoded identity and selected variant.

## Evidence by model

- 100084 uses a Turnigy trace. The [B6 Mini specifications](https://www.skyrc.com/iMax/iMAX_B6mini_Charger) give a lower charge limit.
- 100008 uses [SkyRC B6AC V2 specifications](https://www.skyrc.com/iMAX_B6AC_V2_Charger/) and the [libb6 protocol](https://github.com/maciek134/libb6/tree/4e330d5). Treat state 2 as idle per the physical Turnigy trace. Do not infer errors from stale idle bytes.
- 100069 uses the [Voltcraft examples](https://github.com/alangecker/chargemaster/blob/798322c/spec/Protocol.spec.js) and [technical data, page 95](https://asset.conrad.com/media10/add/160267/c1/-/gl/001359069ML01/manual-1359069-voltcraft-ultimate-1000w-scale-model-multifunction-charger-12-v-40-a-nimh-nicd-lipolymer-li-ion-lifepo-lihv-lead-a.pdf#page=95). The upstream identity example includes a leading zero HID report ID. The public Start and Review paths additionally require a matching 5A measurement reply. Its layout on this model is inferred from libb6, not physically verified. Use ReadActivity for 57 and 55 alone. Settings writes and reset are excluded.
- Model names cross-checked against the [skyrc-usb table](https://github.com/bokic/skyrc-usb/blob/0b02472/src/skyrc-usb.c). Additional models in that table do not imply compatible commands.

## Framing

A hidraw output report contains a zero report ID, then 64 bytes. The message starts with 0F, followed by a length byte, command, selector, payload, an eight-bit sum from command through payload, then FF FF. Length counts the command through the checksum inclusive. Pad the remaining report with zeros. Input reports omit the report ID. Multi-byte measurements are big-endian.

| Hex command | Purpose | Evidence |
| --- | --- | --- |
| 5F | Raw mode at offset 4 and tentative 0.1 A fields at 8 and 9 | Physical 100084 capture, simulated decoding |
| 57 | Identity, ASCII model at offset 5 | Physical read |
| 5A | Settings, pack at offset 18, six channels at offset 20 | Physical read |
| 55 | State at offset 4 and running counters | Physical idle read, simulated running |
| 05 | Program | Captured examples and simulated writes |
| FE | Stop | Simulated |
| 11 | Settings and reset | Vendor reports captured with a USB fixture, simulated writes |

The captured 100084 reply to 5F contained 3C and 14 (hex). The [skyrc-usb interpretation](https://github.com/bokic/skyrc-usb/blob/0b02472/src/skyrc-usb.c) yields 6000 and 2000 mA. The first differs from the Accucel-6 80 W label. These fields are diagnostic only. They neither prove the current rating nor change a profile. For additional SkyRC profiles the selector is a one-bit output mask (A through D). See Channels.cs for addressed 55, 5A and 5F reply handling. These layouts and output counts are simulated. Program reviews include the selected output.

Offsets start at 0F. During operation, 55 offsets 5, 7, 9 and 11 hold capacity, time, output voltage and current. Offsets 13 and 14 are external and internal temperature bytes. Offset 15 holds resistance in milliohms. Offset 17 starts the running balance values. The separate 5A measurements are retained for review. State values 1 through 4 mean running, idle, finished and fault respectively. Ignore idle counter bytes because the device can return stale data. An F0 FF FF response acknowledges receipt of a write. Read the resulting state separately.

The 19-byte program payload consists of chemistry, cell count, mode, four 16-bit fields (charge, discharge, discharge endpoint and termination), option, cycle count, 16-bit trickle current and four reserved zero bytes. Modes depend on chemistry. See ProgramProfile.cs and the full expected reports in tests/Program.cs.

Setting selectors are 00 rest, 01 timer, 02 capacity, 03 sound, 05 temperature and 15 reset (hex). The first payload byte is the channel, zero. The test fixture models readback and failed acknowledgements. No unknown command probing is needed to run it.
