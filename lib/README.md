# lib/

`Ro3Emu.Patcher.dll` goes here. It is not committed: build it from the RO3Emu source
(GPL-3.0) at the tag the launcher targets (`RO3EMU_TAG` in `release.env`):

```
git clone --branch v1.0.39 https://github.com/aethai/ro3emu-server
dotnet build ro3emu-server/src/Ro3Emu.Patcher -c Release
copy ro3emu-server\src\Ro3Emu.Patcher\bin\Release\<tfm>\Ro3Emu.Patcher.dll lib\
```
