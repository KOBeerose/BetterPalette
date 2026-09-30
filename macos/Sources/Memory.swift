// Hands freed-but-dirty malloc pages back to the OS. Startup parsing (the 1.2 MB bang database,
// logo index, clipboard decryption) frees tens of MB that malloc otherwise keeps resident,
// which showed up as ~36 MB of "MALLOC_LARGE (empty)" in vmmap.

import Darwin

enum Memory {
    static func releaseFreedPages() {
        malloc_zone_pressure_relief(nil, 0)
    }
}
