# The Lua language runtime of the host ABI: vendored Lua 5.4.8 compiled as C++, behind rm_get_runtime_api.
# Build: cmake -S . -B build -DCMAKE_BUILD_TYPE=Release && cmake --build build
cmake_minimum_required(VERSION 3.20)
project(ReadyMLua LANGUAGES CXX)

set(CMAKE_CXX_STANDARD 20)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(CMAKE_CXX_VISIBILITY_PRESET hidden)
set(CMAKE_VISIBILITY_INLINES_HIDDEN ON)
set(CMAKE_POSITION_INDEPENDENT_CODE ON)

file(GLOB LUA_SOURCES CONFIGURE_DEPENDS ${CMAKE_CURRENT_SOURCE_DIR}/vendor/lua-5.4.8/*.c)
# As C++, so a Lua error unwinds as an exception through the runtime's own code instead of jumping over it
set_source_files_properties(${LUA_SOURCES} PROPERTIES LANGUAGE CXX)

add_library(readym_lua SHARED ${LUA_SOURCES} src/rm_runtime.cpp src/rm_marshal.cpp src/rm_ecs.cpp)
target_include_directories(readym_lua PRIVATE
    ${CMAKE_CURRENT_SOURCE_DIR}/vendor/lua-5.4.8
    ${CMAKE_CURRENT_SOURCE_DIR}/../ReadyM.Abi/native
    ${CMAKE_CURRENT_SOURCE_DIR}/src)

if (WIN32)
    target_compile_options(readym_lua PRIVATE /EHsc)
else ()
    # POSIX for the libraries compiled in; no dlopen, since no C module is ever loaded
    target_compile_definitions(readym_lua PRIVATE LUA_USE_POSIX)
    target_compile_options(readym_lua PRIVATE -Wall -Wno-deprecated-declarations)
endif ()
