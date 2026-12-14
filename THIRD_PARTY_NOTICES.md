# Third-party notices

## PawnIO.Modules — LpcIO

Copyright © 2023 namazso. Licensed under the [GNU Lesser General Public License, version 2.1 or later](licenses/PawnIO.Modules-LGPL-2.1.txt) (`LGPL-2.1-or-later`). Distributed without warranty.

The build embeds the unmodified, signed `LpcIO.bin` from [PawnIO.Modules 0.2.12](https://github.com/namazso/PawnIO.Modules/releases/tag/0.2.12). The module is downloaded at build time and is not checked into this repository.

- [Module source](https://github.com/namazso/PawnIO.Modules/blob/0.2.12/LpcIO.p) · [source tree and build files](https://github.com/namazso/PawnIO.Modules/tree/0.2.12) · [source archive](https://github.com/namazso/PawnIO.Modules/archive/refs/tags/0.2.12.zip)
- Archive SHA-256: `09698897ce19b92f1043a2e322cfcf0b1fe823e0b576971b178a65244fb0af9d`
- Module SHA-256: `b3896a1cab0d808fca31fe2ebcae045d59dac690da87b17c858bb8da357eb45e`

## PawnIO driver and PawnIOLib

The Windows [PawnIO installation](https://pawnio.eu/) is a separate runtime prerequisite. Neither the driver, `PawnIOLib.dll`, nor the installer is redistributed in this repository. See the [upstream licensing terms and linking exception](https://github.com/namazso/PawnIO#license).

## Redistributing binaries

When distributing a compiled application, provide the corresponding Halley Fans source, build files and the matching LpcIO source and build materials alongside the binaries, together with the license texts and notices. The source links above identify the upstream version; they are not a substitute for providing corresponding source when required.
