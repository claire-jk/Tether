#!/bin/bash
# 不開 Unity 的編譯檢查：用 .NET SDK + UnityEngine 參考組件編譯 Assets/Scripts（含 AI 測試系統）。
# 用法：bash Tools/AITestCompileCheck/check.sh   （需要 dotnet SDK 8；可用 apt-get install -y dotnet-sdk-8.0）
# 只輸出錯誤；沒有輸出且 exit 0 代表編譯通過。
set -u
HERE="$(cd "$(dirname "$0")" && pwd)"
REPO="$(cd "$HERE/../.." && pwd)"
WORK="${AITEST_CC_WORK:-${TMPDIR:-/tmp}/tether-aitest-cc}"
mkdir -p "$WORK"
fetch() { # name version dir
  if [ ! -d "$WORK/$3/lib" ]; then
    curl -sfL "https://api.nuget.org/v3-flatcontainer/$1/$2/$1.$2.nupkg" -o "$WORK/$3.nupkg" || { echo "下載 $1 失敗"; exit 2; }
    mkdir -p "$WORK/$3" && (cd "$WORK/$3" && unzip -qo "../$3.nupkg")
  fi
}
fetch unityengine.modules 2021.3.33 ue
fetch nunit 3.5.0 nunit
# 參考組件是 2021.3，抓不到 Unity 6 中已過時（CS0619，視為錯誤）的 API，這裡另外掃描原始碼。
OBSOLETE=$(grep -rnE "\.GetInstanceID\(|[^.]GetInstanceID\(|FindObjectsSortMode|FindObjectsOfType<|FindObjectOfType<|\.velocity\b|\.drag\b|\.angularDrag\b" "$REPO/Assets/Scripts" --include=*.cs | sed "s|$REPO/||")
if [ -n "$OBSOLETE" ]; then echo "[Unity 6 已過時 API]"; echo "$OBSOLETE"; OBS_FAIL=1; else OBS_FAIL=0; fi
rm -rf "$WORK/src" && mkdir -p "$WORK/src"
cp "$HERE"/stubs/*.cs "$WORK/" 2>/dev/null; mkdir -p "$WORK/stubs" && cp "$HERE"/stubs/*.cs "$WORK/stubs/"
cd "$REPO/Assets"
find ./Scripts -name "*.cs" | while read -r f; do
  mkdir -p "$WORK/src/$(dirname "$f")"
  # Unity 6 API → 2021.3 參考組件的對應名稱
  sed -E 's/\.linearVelocity/.velocity/g; s/FindObjectsByType<([A-Za-z0-9_.]+)>\(\)/FindObjectsOfType<\1>()/g; s/GetEntityId\(\)/GetInstanceID()/g; s/\.linearDamping/.drag/g' "$f" > "$WORK/src/$f"
done
rm -f "$WORK"/*.cs
cat > "$WORK/cc.csproj" <<PROJ
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>netstandard2.1</TargetFramework>
    <LangVersion>9.0</LangVersion>
    <Nullable>disable</Nullable>
    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
    <DefineConstants>UNITY_EDITOR;DEVELOPMENT_BUILD;UNITY_2021_3_OR_NEWER</DefineConstants>
    <NoWarn>CS0414;CS0169;CS0649;CS0219;CS0162;CS0168;CS0067;CS0618</NoWarn>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="src/**/*.cs" />
    <Compile Include="stubs/*.cs" />
    <Reference Include="$WORK/ue/lib/net45/*.dll" />
    <Reference Include="$WORK/nunit/lib/net45/nunit.framework.dll" />
  </ItemGroup>
</Project>
PROJ
cd "$WORK"
OUT=$(dotnet build -nologo -v q 2>&1)
ERR=$(echo "$OUT" | grep -E "error" | sed -E 's/.*\/src\///; s/\[\/.*//' | sort -u)
if [ -n "$ERR" ]; then echo "$ERR"; exit 1; fi
exit $OBS_FAIL
