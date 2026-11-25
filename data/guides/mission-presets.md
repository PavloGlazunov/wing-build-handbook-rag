# Mission presets and how the build estimate is calculated

These are FpvBuildAdvisor's own rules of thumb for fixed-wing (airplane and flying-wing) builds. They are
deliberately simple first-order numbers meant to sanity-check a parts list, not to replace a proper
motor/propeller calculator. Always verify the final motor and propeller choice in a dedicated motor/propeller calculator with the real all-up weight, wingspan, wing area and cell count.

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
4. **Cruise speed** = preset cruise/stall ratio × stall speed, unless the request states a cruise speed.
5. **Required thrust** = preset thrust/weight × AUW. The motor check compares the catalog's maximum static
   thrust (× motor count) with this: ≥ 100 % ok, 80–100 % marginal, below insufficient.
6. **Required cruise power** = preset W/kg × AUW (kg).
7. **Pack energy** = capacity (Ah) × cells × nominal cell voltage (3.6 V Li-ion, 3.7 V LiPo). 80 % of it is
   treated as usable to protect the cells.
8. **Flight time** = usable energy / cruise power. **Still-air range** = flight time × cruise speed. Wind,
   climbs, loiter and the return leg are not included; plan with a safety factor of at least 2 for a round trip.
9. **Cruise current** = cruise power / pack voltage. Compare with the ESC and battery continuous current ratings.

## Worked example

A 860 g build (ZOHD Nano Talon, 23 dm² wing) with a 4S Li-ion 8000 mAh pack, LongRange preset:
stall ≈ 28 km/h, cruise ≈ 39 km/h, required thrust ≈ 300 g, cruise power ≈ 77 W, pack energy 115 Wh,
usable 92 Wh → about 72 minutes and roughly 47 km still-air range.
