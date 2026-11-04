subgrid-pad-need-front = Activate the fabricator from its front face.
subgrid-pad-need-materials = Needs 5 steel sheets and 5 uranium sheets in its material slots (either slot is fine).
subgrid-pad-blocked = Spawn area blocked by another sub-grid.
subgrid-pad-spawned = Sub-grid pad assembled.
subgrid-pad-slot-steel = Steel sheets
subgrid-pad-slot-uranium = Uranium sheets

subgrid-fab-title = Sub-grid fabricator
subgrid-fab-front = ▲ Fabricator side ▲
subgrid-fab-controls = LMB: place (drag to paint)   RMB: erase

subgrid-fab-section-type = Vehicle type
subgrid-fab-section-tools = Tools
subgrid-fab-section-requirements = Requirements
subgrid-fab-section-materials = Materials

subgrid-fab-tool-erase = Eraser
subgrid-fab-tool-floor = Floor
subgrid-fab-tool-stairs = Boarding steps
subgrid-fab-tool-thruster = Thruster
subgrid-fab-tool-core = Antigrav core
subgrid-fab-tool-console = Console
subgrid-fab-tool-gyro = Gyroscope
subgrid-fab-tool-wheel = Wheel

subgrid-fab-type-car = Car
subgrid-fab-type-tank = Tank
subgrid-fab-type-fighter = Fighter
subgrid-fab-type-hover = Hover tank
subgrid-fab-type-car-hint = Wheels drive it on a grid. Thrusters let it fly in open space.
subgrid-fab-type-tank-hint = Tracks on its sides (automatic). Slow and steady. Can fly with thrusters.
subgrid-fab-type-fighter-hint = Fast in space, sluggish over a grid. Small ones are fastest.
subgrid-fab-type-hover-hint = Thrusters on all sides. Heavy damping, rotation locked.

subgrid-fab-hint-floor = Deck plating. The vehicle is every non-empty cell.
subgrid-fab-hint-stairs = Way on/off. Place on an outer edge; faces out automatically.
subgrid-fab-hint-thruster = Place on an outer edge. Exhaust faces out; click again to turn.
subgrid-fab-hint-core = Exactly one. Engages the drive. Placing moves it.
subgrid-fab-hint-console = Exactly one. Pilot seat. Placing moves it.
subgrid-fab-hint-gyro = Lets the vehicle turn. Required for fighters and hover tanks.
subgrid-fab-hint-wheel = Place on an outer edge; the wheel hangs off it. Need 4+, on opposite sides.
subgrid-fab-hint-thruster-ground = Optional. Only pushes in open space with flight on (core).
subgrid-fab-hint-erase = Removes cells. Right mouse button erases with any tool.

subgrid-fab-facing = Facing:
subgrid-fab-facing-auto = Auto
subgrid-fab-facing-n = N
subgrid-fab-facing-e = E
subgrid-fab-facing-s = S
subgrid-fab-facing-w = W

subgrid-fab-req-tiles = Tiles: {$count} / {$max}
subgrid-fab-req-connected = All tiles in one piece
subgrid-fab-req-core = Antigrav core: {$count} / 1
subgrid-fab-req-console = Console: {$count} / 1
subgrid-fab-req-gyro = Gyroscope: {$count} (need 1+)
subgrid-fab-req-gyro-optional = Gyroscope: {$count} (optional)
subgrid-fab-req-wheels = Wheels: {$count} (need {$min}+, both sides), misplaced: {$bad}
subgrid-fab-req-wheels-not-allowed = No wheels on this vehicle type
subgrid-fab-req-thrusters-optional = Thrusters (optional, flight) N {$n} · E {$e} · S {$s} · W {$w}
subgrid-fab-req-stairs = Boarding steps: {$count}, facing in: {$bad}
subgrid-fab-req-thrusters = Thrusters N {$n} · E {$e} · S {$s} · W {$w}
subgrid-fab-req-thruster-edge = Thrusters off the edge: {$bad}
subgrid-fab-req-steel = Steel: {$have} / {$need}
subgrid-fab-req-uranium = Uranium: {$have} / {$need}
subgrid-fab-materials-hint = Insert sheets into the machine (either slot).

subgrid-fab-undo = Undo
subgrid-fab-clear = Clear
subgrid-fab-template = Starter
subgrid-fab-template-tooltip = Load a small working vehicle to start from.
subgrid-fab-assemble = Assemble
subgrid-fab-ready = Blueprint valid — press Assemble.
subgrid-fab-need-materials = Blueprint valid — insert materials.

subgrid-fab-err-empty = Place at least one floor tile.
subgrid-fab-err-connected = All tiles must touch — the design is split in pieces.
subgrid-fab-err-core = Place exactly one antigrav core.
subgrid-fab-err-console = Place exactly one console.
subgrid-fab-err-gyro = Place at least one gyroscope.
subgrid-fab-err-stairs = Place at least one boarding step on an outer edge.
subgrid-fab-err-stairs-inward = A boarding step faces inward — it must face out (red cell).
subgrid-fab-err-thrusters-cardinal = Need at least one thruster facing each way (N, E, S, W).
subgrid-fab-err-thrusters-edge = A thruster is not on an outer edge (red cell).
subgrid-fab-err-wheels = A car needs 4+ wheels on outer edges, on two opposite sides.
subgrid-fab-err-wheels-not-allowed = Only cars have wheels — remove them (red cells).

subgrid-antigrav-enabled = Antigrav drive engaged. Pilot from the shuttle console.
subgrid-antigrav-disabled = Antigrav drive disengaged.
subgrid-antigrav-broken = The antigrav core is broken and will not engage.
subgrid-decay-start = Without a working core the pad starts coming apart!
subgrid-antigrav-host-moving-block = Cannot unlock antigrav while the supporting grid is moving. Wait until it stops.
subgrid-antigrav-host-moving-forced = Antigrav parked: supporting grid is moving.
subgrid-antigrav-verb-cycle-mode = Cycle movement mode
subgrid-antigrav-verb-fly = Switch to flight
subgrid-antigrav-verb-drive = Switch to driving
subgrid-antigrav-flight-on = Flight mode: thrusters work in open space. Over a grid it still drives.
subgrid-antigrav-flight-off = Driving mode.
subgrid-antigrav-mode-set = Movement mode: {$mode}

arc-port-name-path-out = Arc path out
arc-port-description-path-out = Lays an arc path to the linked stop.
arc-port-name-path-in = Arc path in
arc-port-description-path-in = Receives an arc path from another stop.
arc-port-name-call = Arc call
arc-port-description-call = A signal here calls the network's arc hover to this stop.
arc-port-name-console = Arc stop
arc-port-description-console = The stop this console controls.
arc-port-name-console-in = Arc console
arc-port-description-console-in = Console controlling this stop.

subgrid-fab-type-arc = Arc hover
subgrid-fab-type-arc-hint = Rides the arc path between stops. Steps, a core, optional console.
subgrid-fab-err-arc-parts = Arc hovers carry no thrusters, wheels or gyroscopes.
subgrid-fab-err-arc-console = At most one console per arc platform.

arc-status-none = No hover in this network
arc-status-derailed = Off the network!
arc-status-at = Waiting at {$stop}
arc-status-heading = Heading to {$stop}
arc-status-manual = Under manual control
arc-status-idle = Idle
arc-console-no-hover = No arc hover in this network.
arc-console-no-stop = This console is not linked to a stop (link it, or place it next to one).
arc-build-no-path = This stop has no path: link it to another stop first.
arc-build-exists = This network already has a hover.
arc-build-invalid = The hover design is not valid.
arc-build-done = Arc hover assembled.

arc-console-title = Arc stop console
arc-console-tab-network = Network
arc-console-tab-schedule = Schedule
arc-console-tab-build = Build hover
arc-console-home = This stop: {$stop}
arc-console-home-none = Not linked to a stop
arc-console-stops = Stops in network: {$count}
arc-console-hovers = Hovers: {$count} ({$platforms} platforms)
arc-console-status = Hover: {$status}
arc-console-call-here = Call hover here
arc-console-send = Send to selected stop
arc-console-schedule-run = Run schedule (loop)
arc-console-schedule-add = Add selected stop
arc-console-schedule-remove = Remove
arc-console-schedule-up = Up
arc-console-schedule-dwell = Wait (s):
arc-console-schedule-apply = Apply schedule
arc-console-platforms = Platforms:
arc-console-build = Build hover
