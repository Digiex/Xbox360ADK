# Dot-sourced by the scripts that link an app's host in WSL (New-RuntimeProfile.ps1, Aot-XboxApp.ps1): the kit's native
# platform, native\, as link_check.sh's NATIVE and NATIVE_REGISTER. Needs Wsl.ps1.

# The USB mouse's driver runs where there are no floating-point registers, so its own Makefile compiles and checks it, and
# the host takes the assembly (native/usbmouse/Makefile, asm).
function Get-AdkNative([string]$Distro, [string]$Xsdk) {
    $native = ConvertTo-WslPath (Resolve-Path (Join-Path $PSScriptRoot '..\native')).Path
    $built = "$(Invoke-Wsl $Distro 'echo ~')/build/adk-usbmouse"
    # (No double quotes in what goes to WSL: wsl.exe's command line loses them.)
    Invoke-Wsl $Distro "make -s -C '$native/usbmouse' asm XSDK=`$(echo $Xsdk) OUT=$built > /dev/null" | Out-Null
    $files = "$native/xenon_display.c $native/xenon_display_shaders.c $native/xenon_mouse.c $built/usb_mouse.s $built/hid_mouse.s"
    "NATIVE='$files' NATIVE_REGISTER='adk_native_register adk_mouse_register'"
}
