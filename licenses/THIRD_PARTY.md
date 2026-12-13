# Local runtime provenance

FilmCreator launches FFmpeg as a separate executable using process arguments.

- File: tools/ffmpeg.exe
- Copied without modification from C:/Tools/FilmCreator-WLMP-Tests/tools/imageio-ffmpeg/imageio_ffmpeg/binaries/ffmpeg-win-x86_64-v7.1.exe
- SHA-256: 2ce797a0f88d7f067180338fb227f7b1928ea727bd9a4d7a1d022f7c52af71a3
- Version reported by the binary: FFmpeg 7.1 essentials_build, www.gyan.dev
- Binary license reported by ffmpeg -L: GNU GPL version 3 or later. See GPL-3.0.txt. The Python wrapper's BSD license does not replace the binary license.
- Upstream: https://ffmpeg.org/ ; binary distributor: https://www.gyan.dev/ffmpeg/builds/ ; wrapper distribution: https://github.com/imageio/imageio-ffmpeg
- This task produces a local application. A public distribution package with complete corresponding third-party sources is not prepared here.

No Microsoft Movie Maker binaries or templates are bundled in this application. Historical research documents remain separate from the implementation.

FilmCreator launches `tools/filmcreator-ultra-key.exe` as a separate process. It links the FilmCraft 0.17.0 CPU render library from source archive revision `4a56be9cff419a5a9b16a25259c97dc823ca8bae`. The source archive SHA-256 is `2B9583CACB57FD5ABC092E5ECED14843A50946FCCFEFD7D2833E666E5727F2CE`. FilmCraft license texts, notices and font licenses are under [FilmCraft](FilmCraft/NOTICE).
