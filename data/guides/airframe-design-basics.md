# Choosing a fixed-wing airframe, and what is special about a flying wing

General rules of thumb for picking or designing an electric fixed-wing FPV or mapping airplane. They help narrow
the choice; they are not a substitute for the airframe maker's manual or for aerodynamic design work. Numbers for
weight, wing and power train come from `size_propulsion` and `estimate_build` (see propulsion-sizing.md and
mission-presets.md).

## Airplane or multirotor

An airplane carries its weight on the wing, so the motor only has to overcome drag. For the same battery it
flies much longer and farther than a multirotor and can carry more, which is why long-range and mapping flights
use airplanes. The price: it cannot hover, needs open space to fly, turn and land, and must always keep moving
forward. A mid-size electric airplane typically flies 20 to 60 minutes or more at cruise throttle. After a motor
failure an airplane can still glide to a landing.

Check before buying that the flight controller and firmware support the airframe type (flying wing with elevons,
V-tail, twin motor with differential thrust).

## Common airframe types

| Type | Layout | Good at | Watch out for |
|------|--------|---------|---------------|
| Flying wing / delta | No tail, two elevons, motor usually at the rear so the nose is free for a camera | Simple, robust, compact, fast | Flies and lands fast; centre of gravity is critical; all turns are banked |
| Motor glider | Long high-aspect wing, T or V tail, motor in the nose | Longest flight time, slow and efficient | Little payload; nose propeller means the camera goes under the belly; long wing to transport |
| Pusher with tail boom(s) | Motor behind the wing, tail on a boom or twin booms below or beside the propeller | Most versatile: clear nose for a camera, good payload, decent speed and endurance; high-mounted propeller makes hand launch safe and stays clear of the ground on landing | Bulkier than a wing |
| Conventional tractor | Motor in the nose, straight or tapered wing, classic tail | Widely available, well known handling | Propeller in the camera view; scale details add weight and drag; wooden models break in a crash |
| Non-standard | For example a forward-swept, inverted-delta planform with a rear motor | Varies by model | Less community knowledge, fewer spare parts |

## Size

- Transport usually sets the limit. Wings up to about 2 m span are practical when they detach from the fuselage.
  A flying wing whose halves do not detach is usually kept under about 1.2 m span.
- 1 to 2 m span is the flexible middle: enough payload for FPV gear, a flight controller, GPS and sensors without
  counting every gram, and motors, ESCs, batteries and servos for this size are easy to find.
- For very long flights look at a glider-type airframe of 2 m span or more, accepting a small payload.
- Flying manually for more than 20 to 30 minutes is tiring; long flights are for autopilot modes.

## Materials

- **EPO foam**: light, fairly stiff, smooth; the usual choice. In a crash it compresses or breaks along a weak
  line and can be glued back together.
- **EPP foam**: more flexible and rubbery, a little heavier, close to indestructible; common on small wings.
- **EPS foam**: packaging-type foam, mostly air, weakest of the three.
- **Balsa**: light and stiff but slow to build and badly damaged by even light impacts.
- **Composites** (fibreglass, carbon): mostly used as reinforcement on small airframes.

Foam wings are not stiff enough on their own. Spars (fibreglass or carbon rods or tubes glued into channels in
the wing) carry the bending load. This is also what limits foam airframes to roughly 2 m span.

Use glue that is safe for foam; some adhesives and paints dissolve it.

## Launch and landing

- **Hand launch**: the usual way for wings, gliders and pushers without landing gear. A rear propeller close to
  the hand is a hazard; a high-mounted pusher propeller is safer. A second person throwing helps.
- **Catapult / bungee**: gets a heavy or fast airframe to flying speed reliably, at the cost of extra gear to
  carry and set up.
- **Runway**: needs wheels and a flat, ideally paved strip.
- **Belly (skid) landing**: the normal landing for airframes without landing gear, on flat grass. Pick the
  landing spot before the flight; replaceable skid plates take the wear.
- **Net**: works where there is no room to land, but takes time to set up.

Static thrust decides the launch. A hand-launched airframe with a thrust-to-weight ratio at the low end of its
mission preset (see mission-presets.md) needs a firm, level throw and some height to accelerate; 0.6 or more of the
all-up weight makes hand launches relaxed.

## Power train

Start from the airframe maker's recommended motor, propeller and cell count when there is one, and adjust for
your actual all-up weight. An under-powered airplane will not climb away from the launch and tends to stall and
porpoise; a heavily over-powered one carries dead weight and can be hard to control at full throttle. For a
calculation from weight and wing area see propulsion-sizing.md.

## Flying wing specifics

A flying wing has no horizontal tail, so several things that a tail normally takes care of have to be solved in
the wing itself.

- **Pitch stability.** The wing is balanced in pitch by a reflex airfoil (trailing edge curved slightly upward),
  by washout (wing tips twisted to a lower angle of attack so they do not stall first), by sweep combined with
  washout, or a mix of these. Reflex and washout cost some maximum lift, so a flying wing stalls a little faster
  than a tailed airplane with the same wing loading.
- **Centre of gravity (CG).** It sits well forward: typically at 15 to 25 % of the mean aerodynamic chord, depending
  on the planform and airfoil. Always use the CG the maker marks on the airframe when there is one.
  Moving the CG back makes the wing more agile but removes the stability margin quickly, and a tail-heavy wing is
  close to unflyable. Moving it forward adds stability but needs more up-elevon to hold the nose, which costs
  drag. The CG must be ahead of the wing's neutral point; putting it at the centre of lift is not enough.
- **Battery as ballast.** The battery is the heaviest movable part and the main tool for setting the CG. Lay out
  the bay so the battery can slide forward and back without re-arranging the electronics, and re-check the CG
  after every change of battery or payload.
- **Elevons.** Two surfaces do the work of ailerons and elevator. Set up the elevon mixing in the flight
  controller, and choose servo arm and horn lengths so the full servo travel is used: this keeps resolution and
  torque.
- **Flutter.** At speed a soft wing or sloppy linkages let the elevons or wing panels oscillate, which can destroy
  the wing in seconds. Stiff spars, slop-free servos and short, rigid pushrods matter more on a wing than on a
  tailed airplane.
- **Stabilisation.** A flight controller with stabilised and auto-level modes makes the first flights and the
  launch much easier.

### One motor or two

- **One motor** (pusher at the rear, or tractor in the nose): simpler wiring and power train, lower weight, one
  larger and more efficient propeller, no asymmetric thrust. Downsides: propeller torque rolls the wing a little,
  and a pusher propeller works in the disturbed air behind the centre section, which adds noise and vibration.
- **Two motors** (on the wing panels): the nose and centre stay free for payload, camera and sensors; with
  differential thrust the motors help with yaw; if one motor fails the other can, with suitable control, bring
  the airframe back. Downsides: two motors and two ESCs weigh more, power leads are longer, and unequal thrust
  yaws the airframe.

Thrust is shared: with two motors each one needs half of the required static thrust.

### Wing loading

Wing loading (all-up weight divided by wing area) decides how the wing feels. A lightly loaded wing floats, lands
slowly and forgives mistakes but is thrown around by wind. A heavily loaded one penetrates wind and flies fast but
needs a fast launch and a long, fast landing approach.
