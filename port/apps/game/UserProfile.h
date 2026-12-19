#pragma once

// Keep user data across ARM64 rebuilds. The build-local Profile still holds
// Waylith's temporary files, logs, renderer cache and captured frame.
#define NX_GAME_USER_PARENT "/switch/RimWorld-NX/User"
#ifndef NX_GAME_VARIANT
#define NX_GAME_VARIANT ""
#endif
#define NX_GAME_USER NX_GAME_USER_PARENT "/1.7" NX_GAME_VARIANT
