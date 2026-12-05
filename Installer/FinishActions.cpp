#include <windows.h>
#include <commctrl.h>
#include <msi.h>
#include "wix5-headers/BootstrapperApplicationTypes.h"
#include "wix5-headers/BAFunctions.h"

// Let both visible Done controls use the native button renderer while keeping
// launch path expansion and process startup in WixStdBA's normal handler.
static HWND launchButton;

static HRESULT WINAPI OnMessage(BA_FUNCTIONS_MESSAGE message, LPVOID args, LPVOID results, LPVOID)
{
    if (message == BA_FUNCTIONS_MESSAGE_ONTHEMECONTROLLOADED)
    {
        auto control = static_cast<BA_FUNCTIONS_ONTHEMECONTROLLOADED_ARGS*>(args);
        if (control->wzName && !lstrcmpW(control->wzName, L"LaunchButton"))
            launchButton = control->hWnd;
    }
    else if (message == BA_FUNCTIONS_MESSAGE_ONTHEMECONTROLWMCOMMAND)
    {
        auto control = static_cast<BA_FUNCTIONS_ONTHEMECONTROLWMCOMMAND_ARGS*>(args);
        if (HIWORD(control->wParam) == BN_CLICKED && control->wzName &&
            !lstrcmpW(control->wzName, L"FinishAndLaunch") && IsWindow(launchButton))
        {
            SendMessageW(GetParent(launchButton), WM_COMMAND,
                MAKEWPARAM(GetDlgCtrlID(launchButton), BN_CLICKED), reinterpret_cast<LPARAM>(launchButton));
            static_cast<BA_FUNCTIONS_ONTHEMECONTROLWMCOMMAND_RESULTS*>(results)->fProcessed = TRUE;
        }
    }
    return S_OK;
}

extern "C" __declspec(dllexport) HRESULT WINAPI BAFunctionsCreate(
    const BA_FUNCTIONS_CREATE_ARGS*, BA_FUNCTIONS_CREATE_RESULTS* results)
{
    results->pfnBAFunctionsProc = OnMessage;
    return S_OK;
}
