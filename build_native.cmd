@call "C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\VC\Auxiliary\Build\vcvars64.bat" > nul 2>&1
@cd /d "C:\Users\ziedd\Desktop\ZiedTechNetworkingLAB\NativePing"
@cl /LD /I. ping.c /Fe:"C:\Users\ziedd\Desktop\ZiedTechNetworkingLAB\NativePing\Release\NativePing.dll" iphlpapi.lib ws2_32.lib
