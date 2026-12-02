# Sizing the wing and the power train of an electric airplane

These are WingBuildHandbook's own first-order formulas for an electric fixed-wing airplane or flying wing: how big
the wing must be, how much thrust is needed, and which propeller, motor KV, ESC and battery follow from that.
The `size_propulsion` tool runs exactly these steps. Propeller thrust and power use fixed coefficients, so the
result is a starting point: confirm the final choice in a propeller calculator or against the motor maker's
thrust table, and when the airframe maker recommends a motor and propeller, start from that recommendation.

## Inputs

- All-up weight (AUW) in grams: everything that flies, including battery and payload.
- Wing area in dm² (100 dm² = 1 m²) and wingspan in mm; or a wanted stall speed when the wing is not designed yet.
- Maximum lift coefficient Cl; 1.0 is assumed when unknown. Typical airfoils give 0.2 to 1.2 before the stall.
- Battery cell count (S) and number of motors.
- Mission preset (LongRange, Trainer, Sport, Glider, Racer; see mission-presets.md) or a wanted flight speed.
- Air temperature and altitude of the flying site.
- Optional: largest propeller diameter that fits, and a wanted flight time.

## Step 1. Air density

Pressure at altitude h (m): P = 101325 · (1 − 0.0065 · h / 288.15)^5.255 Pa.
Density: ρ = P / (287.05 · T), with T in kelvin (°C + 273.15).

At sea level and 15 °C ρ = 1.225 kg/m³. Hot or high air is thinner: at 25 °C and 500 m ρ = 1.115 kg/m³, about 9 %
less. Thinner air raises stall speed and lowers propeller thrust and power. With an altitude but no temperature, the
standard temperature at that altitude (15 °C − 6.5 °C per 1000 m) is used.

## Step 2. Lift, stall speed and wing area

Lift in level flight equals weight: L = ½ · ρ · v² · S · Cl = m · g, with m in kg, S in m², v in m/s, g = 9.81 m/s².

- **Stall speed** (slowest level flight): v = sqrt( 2 · m · g / (ρ · S · Cl) ). Multiply by 3.6 for km/h.
- **Wing area for a wanted stall speed**: S = 2 · m · g / (ρ · v² · Cl).
  Example: 1.2 kg, 10 m/s (36 km/h), Cl 1.0 at sea level → S = 0.192 m² = 19.2 dm².
- **Wing loading** = AUW (g) / wing area (dm²). Light wings forgive landing mistakes and fly slowly but are pushed
  around by wind; heavily loaded wings fly and land fast.
- **Aspect ratio** = span² / area. A higher aspect ratio lowers induced drag in cruise but makes the wing harder to
  build stiff.

## Step 3. Target speed, pitch speed and thrust

- **Flight speed** = the preset's cruise/stall ratio × stall speed, unless a speed is given.
- **Pitch speed** = 1.25 × flight speed, and never below 2.5 × stall speed. A propeller stops pulling as the airplane
  approaches its pitch speed, so the pitch speed has to be clearly above the speed you want to fly.
- **Static thrust** = the preset's thrust/weight × AUW. With several motors each one delivers its share
  (two motors: half each).

## Step 4. Propeller and RPM

Static thrust of a propeller: T = C_T · ρ · n² · D⁴, with n in revolutions per second, D the diameter in metres and
C_T = 0.10 for a typical two-blade propeller.

For each standard diameter the tool solves this for n (the RPM that gives the thrust), then picks the pitch that
gives the pitch speed at that RPM:

RPM = pitch speed (m/s) · 60 / (pitch (in) · 0.0254).

Pitch is rounded to half an inch. Propellers with a pitch/diameter ratio outside 0.4 to 1.0 are dropped; up to four
with a ratio nearest to 0.65 are returned. A larger propeller turns slower and needs less power for the same thrust,
so take the largest diameter that fits the airframe and the motor.

## Step 5. Motor KV

Under load a motor reaches about 82 % of its no-load speed (KV × voltage), so

KV = RPM / (pack voltage · 0.82), with pack voltage = cells × nominal cell voltage (3.7 V LiPo, 3.6 V Li-ion).

Example: 8200 rpm on 8S LiPo (29.6 V) → KV ≈ 338, so a motor of about 320 to 360 KV.

## Step 6. Power, current, ESC and battery

- **Shaft power**: P = C_P · ρ · n³ · D⁵, with C_P = 0.045 × (pitch / diameter) / 0.47. The coefficient is 0.045 for a
  10x4.7 propeller and grows in proportion to the pitch/diameter ratio: a steeper propeller loads the motor more.
- **Electrical power** = shaft power / 0.82 (motor and ESC losses).
- **Full-throttle current** = electrical power / pack voltage, per motor.
- **ESC rating** ≥ 1.25 × full-throttle current, per motor.
- **Battery capacity** for a flight time t (minutes): capacity (Ah) = average current · t / 60 / 0.8, where the average
  current is the preset's cruise power (W/kg × AUW) / pack voltage and only 80 % of the capacity is treated as usable.
  Flying at full throttle draws far more than the cruise figure.

## Checking a motor you already have

When the motor's KV, its propeller and the cell count are known, the same formulas run forward:
RPM = 0.82 × KV × pack voltage, then thrust, power, current and pitch speed. The verdicts compare the thrust with the
required static thrust (≥ 100 % ok, 80–100 % marginal, below insufficient), the pitch speed with the required pitch
speed, and the current with the motor's maximum current.

Check against a real motor: an 880 KV motor with a 10x4.7 propeller on 4S LiPo (14.8 V) gives 10680 rpm, about
1650 g of thrust, about 400 W and 27 A by these formulas; its maker's thrust table lists 1650 g at 403 W and 27.2 A.

## Worked example

A 4.5 kg flying wing, 60 dm² wing area, 1750 mm span, Cl 1.0, 8S LiPo, two motors, Sport preset, 25 °C at 500 m:

- air density 1.115 kg/m³; wing loading 75 g/dm²; aspect ratio 5.1;
- stall speed 11.49 m/s ≈ 41.3 km/h; flight speed 2.0 × stall ≈ 82.7 km/h; pitch speed ≈ 103.4 km/h;
- static thrust 0.8 × 4500 = 3600 g, 1800 g per motor;
- propeller options 10x6, 11x7, 12x8.5 and 13x10;
- with the 12x8.5: about 8130 rpm, motor about 335 KV, shaft power about 494 W, electrical about 603 W,
  about 20.4 A per motor at full throttle, ESC of at least 25.5 A per motor;
- battery for a 6 minute flight at the Sport cruise power (900 W, 30.4 A): about 3800 mAh.

## Limits of the model

- The coefficients describe an average two-blade propeller. Folding, three-blade and very small or very large
  propellers differ, and so does the same size from different makers.
- Static thrust says how the airplane launches and climbs; thrust in flight is lower and falls to zero at the pitch
  speed.
- The motor must also be able to take the power: check its maximum current and power, and its weight against the
  airframe's balance.
- Take-off, climb and wind are not part of the battery figure.
