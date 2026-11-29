// Xvoid: tells the engine (victory.exe, the same process) whether the player is in a vehicle.
//
// The engine turns the mouse and keyboard into a controller, and the game puts shooting and accelerating on the same trigger
// (RT) and aiming and braking on the other (LT), so one key cannot be right for both on foot and in a car. The engine's
// bindings.ini has Drive.RT and Drive.LT lines for the car; it uses them while this variable is 1. The trainer already works out
// every frame whether the player is in a vehicle (the "[vehicle]" on its status line): this only passes that on, when it changes.
//
// Included by the installer in place of <cstdlib>, so it includes that itself. Plain ASCII: MSVC reads an include without a byte
// order mark as ANSI.
#pragma once

#include <cstdlib>

namespace xvoid_drive {

// Sets XVOID_DRIVING to 1 or 0 in this process. The engine reads it a few times a second.
inline void Publish(bool inVehicle) {
    static int last = -1;
    const int now = inVehicle ? 1 : 0;
    if (now == last) return;
    last = now;
#ifdef _WIN32
    _putenv_s("XVOID_DRIVING", now ? "1" : "0");
#else
    setenv("XVOID_DRIVING", now ? "1" : "0", 1);
#endif
}

}  // namespace xvoid_drive
