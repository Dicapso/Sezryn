#!/usr/bin/env bash
# Vahid testlər + real işlək fayllarda yalançı xəta yoxlaması
cd "$(dirname "$0")"
dotnet build Tests/Tests.csproj -c Release --nologo -v q || exit 1
PY=$(python -I -c "import sysconfig;print(sysconfig.get_path('stdlib').replace(chr(92),'/'))")
mapfile -t P < <(ls "$PY"/*.py | head -120)
mapfile -t J < <(find "/c/Program Files/nodejs/node_modules/npm/lib" -name '*.js' | sort | head -120)
./Tests/bin/Release/net10.0-windows/Tests.exe "${P[@]}" "${J[@]}"
