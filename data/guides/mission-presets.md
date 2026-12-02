# Mission presets and how the build estimate is calculated

These are WingBuildHandbook's own rules of thumb and first-order physics for fixed-wing (airplane and flying-wing)
builds. They sanity-check a parts list; they do not replace a proper motor/propeller calculator. Choosing the
propeller, motor KV, ESC and battery size is covered in propulsion-sizing.md. Always verify
the final motor and propeller choice in a dedicated motor/propeller calculator with the real all-up weight, wingspan, wing
area and cell count.

## The presets

| Preset    | Cruise / stall | Thrust / weight | Cruise power | Typical airframe                                   |
|-----------|----------------|-----------------|--------------|----------------------------------------------------|
| LongRange | 1.4            | 0.35            | 90 W/kg      | Efficient pusher or wing flown slow for endurance (Nano Talon, Dart XL, Mini Talon) |
| Trainer   | 1.5            | 0.5             | 130 W/kg     | High-wing trainer, relaxed flying                  |
| Sport     | 2.0            | 0.8             | 200 W/kg     | Fast wing or sport plane, some aerobatics           |
| Glider    | 1.3            | 0.3             | 70 W/kg      | Motor glider; motor only for climb                 |
| Racer     | 3.0            | 1.2             | 350 W/kg     | Racing wing, full-throttle flying                  |

- **Cruise / stall**: how much faster than stall speed the model is flown in cruise.
- **Thrust / weight**: static thrust the motor must deliver as a fraction of all-up weight (AUW).
  Fixed-wing aircraft fly fine below 1:1; only racers need more thrust than weight.
- **Cruise power**: electrical power drawn in level cruise per kilogram of AUW. This is the number that
  decides flight time; peak power for take-off and climb is higher.

If a request names no preset, the airframe's catalog entry decides; if that is empty too, **LongRange**
is assumed and the assumption is reported.

## Formulas

1. **All-up weight (AUW)** = sum of every part's weight × quantity + payload.
2. **Wing loading** = AUW (g) / wing area (dm²). Under ~40 g/dm² is light and slow; 60–80 g/dm² is a fast wing.
3. **Stall speed** v = sqrt( 2 · m · g / (ρ · S · Cl) ) with m in kg, S in m², ρ = 1.225 kg/m³ and g = 9.81 m/s².
   Cl (maximum lift coefficient) defaults to 1.0 when the catalog does not give one. Convert m/s to km/h by × 3.6.
   When the request gives the air temperature or the altitude of the flying site, ρ is recalculated for them
   (25 °C at 500 m gives 1.115 kg/m³; formula in propulsion-sizing.md) and is used in the drag polar too.
4. **Cruise speed** = preset cruise/stall ratio × stall speed, unless the request states a cruise speed.
5. **Required thrust** = preset thrust/weight × AUW. The motor check compares the catalog's maximum static
   thrust (× motor count) with this: ≥ 100 % ok, 80–100 % marginal, below insufficient.
6. **Cruise power**, two models:
   - **Drag polar** (used when wingspan, wing area and a cruise speed are known). In level flight lift equals
     weight, so CL = 2 · m · g / (ρ · V² · S). Drag coefficient CD = CD0 + CL² / (π · e · AR) with aspect ratio
     AR = span² / area, Oswald efficiency e = 0.65 and CD0 = 0.06 unless the catalog gives the airframe's own Cd0.
     Drag = ½ · ρ · V² · S · CD; aerodynamic power = drag × V; electrical power = aerodynamic power / 0.5
     (motor, ESC and propeller together) + avionics. Avionics are the flight controller, receiver, GPS, VTX and
     camera with a known current draw, at the voltage of the rail they sit on. Servos are not counted.
   - **Preset W/kg** (fallback when the geometry is unknown, or when forced): preset W/kg × AUW (kg).
   When the polar gives less than half of the preset's power the estimate says so: fuselage, antennas and rough
   finish usually cost more, so endurance and range are then optimistic.
7. **Pack energy** = capacity (Ah) × cells × nominal cell voltage (3.6 V Li-ion, 3.7 V LiPo). 80 % of it is
   treated as usable to protect the cells.
8. **Flight time** = usable energy / cruise power. **Still-air range** = flight time × cruise speed: one way,
   on all the usable energy, no wind.
9. **Radius** (out and back) keeps a 20 % reserve and flies out into a steady wind and back with it:
   radius = 0.8 · flight time / (1 / (V − wind) + 1 / (V + wind)). Wind lowers the radius even though the tailwind
   leg is faster, because the headwind leg takes more time than the tailwind leg saves. With a wind at or above
   the airspeed no return is possible. Take-off and climb energy are not included.
10. **Cruise current** = cruise power / pack voltage. Compare with the ESC and battery continuous current ratings.

## Link range

The estimate also gives how far the radio links reach, from the free-space link budget:
range (km) = 10 ^ ((P_tx + G_tx + G_rx − fade margin − sensitivity − 32.44 − 20 · log10(f_MHz)) / 20), with
transmit power in dBm, antenna gains in dBi, a 10 dB fade margin, receiver sensitivity in dBm (negative) and
the band's centre frequency (915, 2440, 5800, 1280 MHz).

- **Control link**: the receiver's band and sensitivity from the catalog; when the catalog has no sensitivity,
  a typical value (-112 dBm at 900 MHz, -105 dBm at 2.4 GHz, ExpressLRS class). The radio is assumed at
  250 mW unless stated. A 900 MHz link reaches several times farther than 2.4 GHz at the same power.
- **Video link**: the VTX's output power and band; a typical -90 dBm (5.8 GHz) or -95 dBm (1.3 GHz) video
  receiver sensitivity. Goggles and ground receivers vary a lot.
- Antennas are assumed 2 dBi on both ends unless the catalog gives the antenna gain.
- The numbers are free-space line-of-sight upper bounds. Terrain, trees and antenna orientation only shorten
  them. The **limiting factor** is whichever is shortest: the battery radius, the control link or the video link.

## Worked example

A 860 g build (ZOHD Nano Talon, 23 dm² wing, 860 mm span) with a 4S Li-ion 8000 mAh pack, LongRange preset:
stall ≈ 28 km/h, cruise ≈ 39 km/h, lift-to-drag ≈ 5.1, cruise power ≈ 36 W (drag polar, no avionics counted),
pack energy 115 Wh, usable 92 Wh → about 155 minutes and 100 km still-air range. With the preset W/kg
instead (77 W) it would be about 71 minutes and 46 km. The polar figure is under half of the preset's, so the
estimate flags it as optimistic; plan with the lower number until a real flight proves otherwise. The radius
with 20 % reserve is about 40 km without wind and about 30 km in a 20 km/h wind.
