#pragma once
#include <windows.h>
// Do not weaken the target's CET policy. The current trampolines/thread-context
// updates are not validated for hardware-enforced shadow stacks.
inline bool HookProcessAllowed(HANDLE process){
    PROCESS_MITIGATION_USER_SHADOW_STACK_POLICY policy{};
    if(GetProcessMitigationPolicy(process,ProcessUserShadowStackPolicy,&policy,sizeof(policy))){
        if(!policy.EnableUserShadowStack)return true;
        SetLastError(ERROR_NOT_SUPPORTED);return false;
    }
    return GetLastError()==ERROR_INVALID_PARAMETER; // OS without this policy
}
