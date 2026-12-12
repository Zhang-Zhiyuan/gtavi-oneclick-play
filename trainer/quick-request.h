// One interlocked 64-bit slot shared with this game's launcher worker. The low
// word is a catalogue ID. The high word carries the kind, sequence and result.
namespace quickRequest {
volatile LONG64* slot = nullptr;
HANDLE wake = nullptr;
LONG64 active = 0;
unsigned sequence = 0;
constexpr LONG64 resultMask = 0x7000000000000000LL;
constexpr LONG64 occupied = 0x3000000000000000LL, failed = 0x4000000000000000LL;

bool connect() {
    if (slot) return true;
    wchar_t name[100]{};
    DWORD n = GetEnvironmentVariableW(L"GTAVI_ONECLICK_TRAINER_SESSION", name, 100);
    if (!n || n >= 100) return false;
    HANDLE map = OpenFileMappingW(FILE_MAP_READ | FILE_MAP_WRITE, FALSE, name);
    if (!map) return false;
    slot = static_cast<volatile LONG64*>(MapViewOfFile(map, FILE_MAP_READ | FILE_MAP_WRITE, 0, 0, 8));
    CloseHandle(map);
    if (!slot) return false;
    wchar_t eventName[110]{};
    std::swprintf(eventName, 110, L"%ls-Wake", name);
    wake = OpenEventW(EVENT_MODIFY_STATE, FALSE, eventName);
    if (wake) return true;
    UnmapViewOfFile(const_cast<LONG64*>(slot)); slot = nullptr; return false;
}
bool weapon(uint32_t id) {
    if (!connect()) { notice("请通过新版一键玩启动故事模式后再使用此项。"); return false; }
    LONG64 ticket = (static_cast<LONG64>((++sequence) & 0xffff) << 36) |
                    (1LL << 32) | id;
    if (InterlockedCompareExchange64(slot, ticket, 0) != 0) {
        notice("上一项武器领取请求仍在处理，请稍候。"); return false;
    }
    active = ticket;
    SetEvent(wake);
    return true;
}
void finishWeapon() {
    if (!slot || !active) return;
    InterlockedExchange64(slot, 0); active = 0;
    SetEvent(wake);
}
bool reportError() {
    if (!slot || !active) return false;
    LONG64 result = InterlockedCompareExchange64(slot, 0, 0) & resultMask;
    if (result != occupied && result != failed) return false;
    notice(result == occupied ? "Kerosene 的 lab.run 已被占用。可从主菜单的武器页面领取。"
                              : "启动器未能提交请求。请查看运行日志后重试。");
    return true;
}
void disconnect() {
    if (slot) UnmapViewOfFile(const_cast<LONG64*>(slot));
    if (wake) CloseHandle(wake);
    wake = nullptr;
    slot = nullptr; active = 0;
}
}
