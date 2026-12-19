#pragma once

namespace nxlaunch {
enum class Stage : unsigned {
    Files, Profile, Runtime, RimWorld,
    ApplicationMode, Missing, Storage, Memory, Startup, Settings
};
void show(Stage stage) noexcept;
void files(unsigned long long done,unsigned long long total) noexcept;
void error(Stage stage) noexcept;
void close() noexcept;
}
