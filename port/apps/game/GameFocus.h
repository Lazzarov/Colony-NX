#pragma once
#include <stdint.h>

// Only the applet thread calls libnx. The low bit is the current foreground
// state. The remaining bits change on every interruption, including a complete
// HOME/sleep round trip between successive audio polls.
extern "C" uint32_t nxGameFocusSnapshot();
