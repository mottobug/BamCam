# The helper program bamcam-occt of the STEP/IGES import plugin, against Open CASCADE (OCCT) from conda-forge.
#
#   cmake -S . -B build -DCONDA_ENV=<conda environment> -DCMAKE_PREFIX_PATH=<environment, on Windows its Library> -DCMAKE_BUILD_TYPE=Release
#   cmake --build build --config Release
#   cmake --install build --config Release --prefix <out>
#
# The install puts the program and every library it needs from the environment (not those of the system) into <out>,
# found from there: the folder of the program is its library path.
cmake_minimum_required(VERSION 3.21)
project(bamcam_occt CXX)

set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)

find_package(OpenCASCADE REQUIRED)

add_executable(bamcam-occt bamcam_occt.cpp)
target_include_directories(bamcam-occt PRIVATE ${OpenCASCADE_INCLUDE_DIR})

# Reading STEP and IGES, meshing, the booleans of the test part. Toolkit names changed between OCCT versions (TKSTEP
# became TKDESTEP in 7.8): only those this OCCT has are linked.
set(toolkits TKernel TKMath TKG2d TKG3d TKGeomBase TKGeomAlgo TKBRep TKTopAlgo TKPrim TKBO TKBool TKShHealing TKMesh
             TKXSBase TKDE TKDESTEP TKDEIGES TKSTEP TKSTEPBase TKSTEPAttr TKSTEP209 TKIGES)
foreach(toolkit IN LISTS toolkits)
    if(TARGET ${toolkit})
        target_link_libraries(bamcam-occt PRIVATE ${toolkit})
    endif()
endforeach()

if(APPLE)
    set_target_properties(bamcam-occt PROPERTIES INSTALL_RPATH "@executable_path")
elseif(UNIX)
    set_target_properties(bamcam-occt PROPERTIES INSTALL_RPATH "$ORIGIN")
endif()

# Libraries of the system (Windows, glibc, macOS) are not copied; those of the conda environment are.
# On Windows also the environment root: the C++ runtime of conda-forge is there (users need no redistributable).
set(dependency_folders "${CONDA_ENV}/Library/bin" "${CONDA_ENV}" "${CONDA_ENV}/bin" "${CONDA_ENV}/lib")
install(TARGETS bamcam-occt
    RUNTIME_DEPENDENCIES
        DIRECTORIES ${dependency_folders}
        PRE_EXCLUDE_REGEXES "api-ms-.*" "ext-ms-.*"
        POST_EXCLUDE_REGEXES ".*[Ss][Yy][Ss][Tt][Ee][Mm]32/.*" "^/lib/.*" "^/lib64/.*" "^/usr/lib/.*" "^/usr/lib64/.*"
                             "^/System/.*" "^/usr/lib/system/.*"
    RUNTIME DESTINATION .
    LIBRARY DESTINATION .
    FRAMEWORK DESTINATION .)
