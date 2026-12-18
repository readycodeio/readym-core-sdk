# Lua 5.4.8, vendored

The library sources of the official release, unmodified: `src/` of `lua-5.4.8.tar.gz` from
https://www.lua.org/ftp/, without `lua.c` and `luac.c` (the standalone interpreter and compiler).

- SHA-256 of the tarball: `4f18ddae154e793e46eeab727c59ef1c0c0c2b744e7b94219710d76f530629ae`, as lua.org lists it
- Licence: MIT, stated at the end of `lua.h`

`ReadyM.Lua` compiles these as C++, so a Lua error unwinds as a C++ exception through the runtime's own code.
