# Building Main Menu Enhancements 0.9.1

Use the project for your edition. The game libraries must come from your own installation. Neither project automatically installs its output.

## Vanilla

Open a Visual Studio Developer PowerShell in the repository root with the .NET Framework 4.7.2 developer pack installed. Replace the example game path with your KSP2 folder containing BepInEx and SpaceWarp.

```powershell
msbuild .\MainMenuEnhanced\MainMenuEnhanced\MainMenuEnhanced.csproj /p:Configuration=Release "/p:KSP2Dir=D:\Games\Kerbal Space Program 2"
```

Copy the compiled MainMenuEnhanced.dll from MainMenuEnhanced/MainMenuEnhanced/bin/Release and MainMenuEnhanced/swinfo.json into BepInEx/plugins/MainMenuEnhanced inside the vanilla game folder.

## Redux

Use the .NET SDK with your Redux installation. Replace the example path with the folder containing KSP2_x64_Data.

```powershell
dotnet build .\Redux\MainMenuEnhanced.Redux.csproj -c Release "-p:ReduxDir=D:\Games\KSP2 Redux"
```

Copy Redux/bin/netstandard2.1/MainMenuEnhanced.Redux.dll and Redux/swinfo.json into mods/MainMenuEnhanced inside the Redux game folder. The title screen displays a fixed 0.2.8.5 string.

Both editions accept optional media in a Backgrounds folder beside the installed DLL. The release downloads include the media.
