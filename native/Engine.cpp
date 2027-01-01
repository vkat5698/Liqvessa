#define AURELIS_EXPORTS
#include "Engine.h"
#include <dwmapi.h>
#include <algorithm>
#include <string>
#include "WindowRounding.h"

namespace {
constexpr wchar_t markerName[] = L"AURELIS.Studio.Recovery.1";
constexpr DWORD attributes[] = {20, 33, 34, 35, 36, 38};

uint64_t Started(HANDLE process) {
    FILETIME created{}, exited{}, kernel{}, user{};
    if (!GetProcessTimes(process, &created, &exited, &kernel, &user)) return 0;
    return (static_cast<uint64_t>(created.dwHighDateTime) << 32) | created.dwLowDateTime;
}

bool SameUser(HANDLE process) {
    HANDLE currentToken{}, targetToken{};
    if (!OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, &currentToken)) return false;
    if (!OpenProcessToken(process, TOKEN_QUERY, &targetToken)) {
        CloseHandle(currentToken);
        return false;
    }
    BYTE currentBuffer[1024]{}, targetBuffer[1024]{};
    DWORD returned{};
    bool same = GetTokenInformation(currentToken, TokenUser, currentBuffer, sizeof(currentBuffer), &returned)
        && GetTokenInformation(targetToken, TokenUser, targetBuffer, sizeof(targetBuffer), &returned)
        && EqualSid(reinterpret_cast<TOKEN_USER*>(currentBuffer)->User.Sid, reinterpret_cast<TOKEN_USER*>(targetBuffer)->User.Sid);
    BYTE currentLevel[256]{}, targetLevel[256]{};
    if (same) {
        same = GetTokenInformation(currentToken, TokenIntegrityLevel, currentLevel, sizeof(currentLevel), &returned)
            && GetTokenInformation(targetToken, TokenIntegrityLevel, targetLevel, sizeof(targetLevel), &returned);
        if (same) {
            auto currentSid = reinterpret_cast<TOKEN_MANDATORY_LABEL*>(currentLevel)->Label.Sid;
            auto targetSid = reinterpret_cast<TOKEN_MANDATORY_LABEL*>(targetLevel)->Label.Sid;
            same = *GetSidSubAuthority(targetSid, *GetSidSubAuthorityCount(targetSid) - 1)
                <= *GetSidSubAuthority(currentSid, *GetSidSubAuthorityCount(currentSid) - 1);
        }
    }
    CloseHandle(targetToken);
    CloseHandle(currentToken);
    return same;
}

bool Identity(HWND window, DWORD& processId, uint64_t& started) {
    if (!IsWindow(window)) return false;
    GetWindowThreadProcessId(window, &processId);
    DWORD targetSession{}, currentSession{};
    if (!ProcessIdToSessionId(processId, &targetSession)
        || !ProcessIdToSessionId(GetCurrentProcessId(), &currentSession) || targetSession != currentSession) return false;
    HANDLE process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, FALSE, processId);
    if (!process) return false;
    started = Started(process);
    bool valid = started && SameUser(process);
    CloseHandle(process);
    return valid;
}

int Check(const LiqvessaSnapshot* snapshot) {
    if (!snapshot) return -1;
    auto window = reinterpret_cast<HWND>(snapshot->window);
    if (!IsWindow(window)) return 1;
    DWORD processId{};
    GetWindowThreadProcessId(window, &processId);
    if (processId != snapshot->processId || reinterpret_cast<uint64_t>(GetPropW(window, markerName)) != snapshot->marker) return 1;
    uint64_t started{};
    if (!Identity(window, processId, started)) return -2;
    return started == snapshot->processStarted ? 0 : 1;
}

bool Cooperative(HWND window) {
    wchar_t className[128]{};
    GetClassNameW(window, className, 128);
    return std::wstring(className) == L"LiqvessaPreviewWindow";
}

std::wstring Property(DWORD attribute) { return L"Liqvessa.Preview.Attribute." + std::to_wstring(attribute); }

void Remember(HWND window, DWORD attribute, uint32_t value) {
    if (Cooperative(window)) SetPropW(window, Property(attribute).c_str(), reinterpret_cast<HANDLE>(static_cast<uint64_t>(value) + 1));
}

uint32_t* Values(LiqvessaStyle& style) { return &style.dark; }
const uint32_t* Values(const LiqvessaStyle& style) { return &style.dark; }

struct Enumeration { LiqvessaWindow* windows; int capacity; int count; };
BOOL CALLBACK Enumerate(HWND window, LPARAM parameter) {
    auto& result = *reinterpret_cast<Enumeration*>(parameter);
    if (result.count >= result.capacity) return FALSE;
    auto style=GetWindowLongPtrW(window,GWL_STYLE),extended=GetWindowLongPtrW(window,GWL_EXSTYLE);
    if (!IsWindowVisible(window) || GetWindow(window, GW_OWNER) || GetWindowTextLengthW(window) == 0
        || (extended&(WS_EX_TOOLWINDOW|WS_EX_NOACTIVATE)) || ((style&WS_POPUP)&&!(style&WS_CAPTION))) return TRUE;
    DWORD processId{};
    uint64_t started{};
    if (!Identity(window, processId, started)) return TRUE;
    auto& entry = result.windows[result.count];
    entry = {};
    entry.window = reinterpret_cast<uint64_t>(window);
    entry.processId = processId;
    GetWindowTextW(window, entry.title, 256);
    GetClassNameW(window, entry.className, 128);
    HANDLE process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, FALSE, processId);
    if (process) {
        DWORD length = 260;
        QueryFullProcessImageNameW(process, 0, entry.executable, &length);
        CloseHandle(process);
    }
    ++result.count;
    return TRUE;
}
}

int __cdecl LiqvessaVersion() { return 3; }
int __cdecl LiqvessaCheck(const LiqvessaSnapshot* snapshot) { return Check(snapshot); }

int __cdecl LiqvessaEnumerate(LiqvessaWindow* windows, int capacity) {
    if (!windows || capacity < 1 || capacity > 4096) return -1;
    Enumeration result{windows, capacity, 0};
    EnumWindows(Enumerate, reinterpret_cast<LPARAM>(&result));
    return result.count;
}

int __cdecl LiqvessaCapture(uint64_t handle, uint64_t marker, LiqvessaSnapshot* snapshot) {
    if (!snapshot || !marker) return -1;
    auto window = reinterpret_cast<HWND>(handle);
    *snapshot = {};
    DWORD processId{};
    if (!Identity(window, processId, snapshot->processStarted)) return -2;
    snapshot->processId = processId;
    snapshot->window = handle;
    snapshot->marker = marker;
    for (unsigned index = 0; index < 6; ++index) {
        if (SUCCEEDED(DwmGetWindowAttribute(window, attributes[index], &Values(snapshot->style)[index], sizeof(DWORD))))
            snapshot->style.mask |= 1u << index;
        else if (Cooperative(window)) {
            auto remembered = reinterpret_cast<uint64_t>(GetPropW(window, Property(attributes[index]).c_str()));
            if (remembered) {
                Values(snapshot->style)[index] = static_cast<uint32_t>(remembered - 1);
                snapshot->style.mask |= 1u << index;
            }
        }
    }
    if(RegionRoundingSupported(window))snapshot->style.mask|=64u;
    if (!SetPropW(window, markerName, reinterpret_cast<HANDLE>(marker))) return -3;
    return 0;
}

int __cdecl LiqvessaApply(const LiqvessaSnapshot* snapshot, const LiqvessaStyle* style) {
    if (!style || Check(snapshot) != 0) return -2;
    if (!style->mask || (style->mask & ~127u) || (style->mask & snapshot->style.mask) != style->mask || ((style->mask&64u)&&style->radius>60)) return -3;
    auto window = reinterpret_cast<HWND>(snapshot->window);
    for (unsigned index = 0; index < 6; ++index) {
        if (style->mask & (1u << index)) {
            if (FAILED(DwmSetWindowAttribute(window, attributes[index], &Values(*style)[index], sizeof(DWORD)))) return -4;
            Remember(window, attributes[index], Values(*style)[index]);
        }
    }
    if((style->mask&64u)&&!ApplyWindowRadius(window,style->radius))return -5;
    return 0;
}

int __cdecl LiqvessaRound(const LiqvessaSnapshot* snapshot,int radius) {
    if(Check(snapshot)!=0)return -2;
    if(radius<0||radius>61||!(snapshot->style.mask&64u))return -3;
    return ApplyWindowRadius(reinterpret_cast<HWND>(snapshot->window),radius)?0:-5;
}

int __cdecl LiqvessaRestore(const LiqvessaSnapshot* snapshot) {
    int identity = Check(snapshot);
    if (identity != 0) return identity;
    auto window = reinterpret_cast<HWND>(snapshot->window);
    bool failed = false;
    if((snapshot->style.mask&64u)&&!ResetWindowRadius(window))failed=true;
    for (unsigned index = 0; index < 6; ++index) {
        if (snapshot->style.mask & (1u << index)) {
            if (FAILED(DwmSetWindowAttribute(window, attributes[index], &Values(snapshot->style)[index], sizeof(DWORD)))) failed = true;
            else Remember(window, attributes[index], Values(snapshot->style)[index]);
        }
    }
    if (!failed) RemovePropW(window, markerName);
    return failed ? -4 : 0;
}
