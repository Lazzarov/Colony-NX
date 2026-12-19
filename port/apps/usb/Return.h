#pragma once
#include <switch.h>
#include <string.h>
#include <stdio.h>

// Only the native receiver can chain-load itself. A managed host exports results in process.
#define NX_USB_APP "sdmc:/switch/NX-USB-Link/NX-USB-Link.nro"
#define NX_USB_FLAG "NXUSB_RETURN_1"
extern "C" void nxUsbResults(const char *id);
