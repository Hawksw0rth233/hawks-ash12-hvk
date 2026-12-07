# Hawks's ASh-12 HVK

A modular ASh-12 double-shot kit and 30-round magazine for SPT 4.1.6.

The HVK fits the handguard slot and feeds both chambers from the rifle's magazine. A full pair consumes two rounds. The kit cycles at 400 RPM, adds 25% recoil and 0.75 kg, and reduces ergonomics by 8 compared with the original handguard. It conflicts with separate barrels and muzzle devices. The 30-round magazine works independently and uses the native magazine loading and unloading penalty.

## Installation

Extract the ZIP into the SPT game directory containing `BepInEx` and `SPT_Runtime`. Install both folders. The client plugin requires the audio bundle beside its DLL. The mod uses the BepInEx and Harmony versions supplied with SPT.

## Building

Build the server with the .NET 10 SDK and the client against the game's managed assemblies. Supply the local game paths as needed.

```powershell
dotnet build Server/Hawks.Ash12Hvk.Server.csproj -c Release "-p:SptRuntime=E:/SPT 4.1.6/SPT_Runtime"
dotnet build Client/Hawks.Ash12Hvk.Client.csproj -c Release "-p:SptGame=E:/SPT 4.1.6"
```

The release contains the final Unity models and audio. To package rebuilt assemblies with these assets, run `python Build/package_release.py <extracted-release-root> <output.zip>` after compiling. The other build scripts support asset preparation from local game files and mesh inputs.

Server GUID: `team.aminus.ash12-hvk`

Client GUID: `team.aminus.ash12-hvk.client`

EFT and Delta Force assets belong to their respective owners.
