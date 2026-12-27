#!/usr/bin/env bash
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$repo_root"

configuration="${CONFIGURATION:-Release}"
work_dir="$(mktemp -d "${TMPDIR:-/tmp}/bitwrite-public-packages.XXXXXX")"
trap 'rm -rf "$work_dir"' EXIT

packages_dir="$work_dir/packages"
samples_dir="$work_dir/samples"
global_packages="$work_dir/global-packages"
mkdir -p "$packages_dir" "$samples_dir" "$global_packages"

plugin_package_ids=(
  "BitWrite.OcelotConsole.Plugin.Abstractions"
  "BitWrite.OcelotConsole.Plugin.Configuration"
  "BitWrite.OcelotConsole.Gateway.Abstractions"
)

all_package_ids=(
  "${plugin_package_ids[@]}"
  "BitWrite.OcelotConsole.SDK"
)

declare -A project_by_id=(
  ["BitWrite.OcelotConsole.Plugin.Abstractions"]="src/BitWrite.OcelotConsole.Plugin.Abstractions/BitWrite.OcelotConsole.Plugin.Abstractions.csproj"
  ["BitWrite.OcelotConsole.Plugin.Configuration"]="src/BitWrite.OcelotConsole.Plugin.Configuration/BitWrite.OcelotConsole.Plugin.Configuration.csproj"
  ["BitWrite.OcelotConsole.Gateway.Abstractions"]="src/BitWrite.OcelotConsole.Gateway.Abstractions/BitWrite.OcelotConsole.Gateway.Abstractions.csproj"
  ["BitWrite.OcelotConsole.SDK"]="src/BitWrite.OcelotConsole.SDK/BitWrite.OcelotConsole.SDK.csproj"
)

declare -A expected_dependencies=(
  ["BitWrite.OcelotConsole.Plugin.Abstractions"]=""
  ["BitWrite.OcelotConsole.Plugin.Configuration"]="BitWrite.OcelotConsole.Plugin.Abstractions JsonSchema.Net"
  ["BitWrite.OcelotConsole.Gateway.Abstractions"]="BitWrite.OcelotConsole.Plugin.Abstractions"
  ["BitWrite.OcelotConsole.SDK"]="Microsoft.Extensions.DependencyInjection Microsoft.Extensions.Http Microsoft.Extensions.Logging.Abstractions Microsoft.Extensions.Options"
)

declare -A version_by_id=()

fail() {
  echo "ERROR: $*" >&2
  exit 1
}

nuspec_for() {
  unzip -p "$1" '*.nuspec'
}

for package_id in "${all_package_ids[@]}"; do
  echo "Packing $package_id"
  dotnet pack "${project_by_id[$package_id]}" \
    --configuration "$configuration" \
    --output "$packages_dir" \
    --verbosity minimal

  nupkg="$(find "$packages_dir" -maxdepth 1 -type f -name "$package_id.*.nupkg" -print -quit)"
  snupkg="$(find "$packages_dir" -maxdepth 1 -type f -name "$package_id.*.snupkg" -print -quit)"
  [[ -n "$nupkg" ]] || fail "missing nupkg for $package_id"
  [[ -n "$snupkg" ]] || fail "missing snupkg for $package_id"

  nuspec="$(nuspec_for "$nupkg")"
  version="$(printf '%s\n' "$nuspec" | sed -n 's:.*<version>\([^<]*\)</version>.*:\1:p' | head -n1)"
  [[ -n "$version" ]] || fail "missing package version for $package_id"
  version_by_id["$package_id"]="$version"

  entries="$(unzip -Z1 "$nupkg")"
  for required in "$package_id.nuspec" "lib/net10.0/$package_id.dll" "lib/net10.0/$package_id.xml" "README.md"; do
    printf '%s\n' "$entries" | grep -Fxq "$required" || fail "$package_id is missing $required"
  done

  if printf '%s\n' "$entries" | grep -Eq '(^|/)(Domain|Application|Infrastructure|Api|Runtime|Migration)\.dll$|(^|/)src/|\.cs$|(^|/)content/|(^|/)tools/|(^|/)build/'; then
    fail "$package_id contains forbidden source or product content"
  fi

  printf '%s\n' "$nuspec" | grep -q '<readme>README.md</readme>' || fail "$package_id nuspec is missing README metadata"

  symbol_entries="$(unzip -Z1 "$snupkg")"
  printf '%s\n' "$symbol_entries" | grep -Fxq "lib/net10.0/$package_id.pdb" || fail "$package_id snupkg is missing the portable PDB"

  mapfile -t actual_dependencies < <(printf '%s\n' "$nuspec" | grep -o '<dependency id="[^"]*"' | sed 's/.*id="//; s/"$//' | sort)
  mapfile -t expected < <(printf '%s\n' "${expected_dependencies[$package_id]}" | tr ' ' '\n' | sed '/^$/d' | sort)
  if [[ "${actual_dependencies[*]:-}" != "${expected[*]:-}" ]]; then
    fail "$package_id has unexpected dependencies: ${actual_dependencies[*]:-<none>}"
  fi

  if [[ "$package_id" == "BitWrite.OcelotConsole.Plugin.Abstractions" ]]; then
    continue
  fi

  if [[ "$package_id" == "BitWrite.OcelotConsole.Plugin.Configuration" || "$package_id" == "BitWrite.OcelotConsole.Gateway.Abstractions" ]]; then
    dependency_version="$(printf '%s\n' "$nuspec" | grep -o '<dependency id="BitWrite.OcelotConsole.Plugin.Abstractions" version="[^"]*"' | sed 's/.*version="//; s/"$//')"
    [[ "$dependency_version" == "$version" ]] || fail "$package_id pins Plugin.Abstractions to $dependency_version instead of $version"
  fi
done

first_plugin_version="${version_by_id[${plugin_package_ids[0]}]}"
for package_id in "${plugin_package_ids[@]}"; do
  [[ "${version_by_id[$package_id]}" == "$first_plugin_version" ]] || fail "Plugin package versions are inconsistent"
done

for sample in \
  "ThirdParty.Plugin.Abstractions.Sample" \
  "ThirdParty.ConfigurationPlugin" \
  "ThirdParty.RuntimePlugin" \
  "BitWrite.Official.RuntimePlugin"; do
  cp -R "samples/$sample" "$samples_dir/"
done

find "$samples_dir" -type d \( -name bin -o -name obj \) -prune -exec rm -rf {} +
find "$samples_dir" -name NuGet.config -delete

cat > "$samples_dir/NuGet.config" <<EOF
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="public-packages" value="$packages_dir" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
</configuration>
EOF

for sample in \
  "ThirdParty.Plugin.Abstractions.Sample" \
  "ThirdParty.ConfigurationPlugin" \
  "ThirdParty.RuntimePlugin" \
  "BitWrite.Official.RuntimePlugin"; do
  echo "Restoring clean sample $sample"
  dotnet restore "$samples_dir/$sample/$sample.csproj" \
    --packages "$global_packages" \
    --no-cache \
    --verbosity minimal
  dotnet build "$samples_dir/$sample/$sample.csproj" \
    --no-restore \
    --configuration "$configuration" \
    --verbosity minimal

  if [[ "$sample" == "BitWrite.Official.RuntimePlugin" ]]; then
    sample_packages="$samples_dir/packages"
    mkdir -p "$sample_packages"
    dotnet pack "$samples_dir/$sample/$sample.csproj" \
      --no-build \
      --no-restore \
      --configuration "$configuration" \
      --output "$sample_packages"

    sample_nupkg="$(find "$sample_packages" -maxdepth 1 -type f -name 'BitWrite.OcelotConsole.Plugin.ReleaseLifecycleSample.1.0.0-preview.1.nupkg' -print -quit)"
    [[ -n "$sample_nupkg" ]] || fail "official Runtime Plugin sample package was not produced"

    sample_entries="$(unzip -Z1 "$sample_nupkg")"
    for required in \
      "BitWrite.OcelotConsole.Plugin.ReleaseLifecycleSample.nuspec" \
      "bitwrite/manifest.json" \
      "bitwrite/runtime.json" \
      "lib/net10.0/BitWrite.OcelotConsole.Plugin.ReleaseLifecycleSample.dll" \
      "lib/net10.0/BitWrite.OcelotConsole.Plugin.ReleaseLifecycleSample.deps.json"; do
      printf '%s\n' "$sample_entries" | grep -Fxq "$required" || fail "official Runtime Plugin sample is missing $required"
    done
  fi
done

mkdir -p "$samples_dir/SdkConsumer"
cat > "$samples_dir/SdkConsumer/SdkConsumer.csproj" <<EOF
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="BitWrite.OcelotConsole.SDK" Version="${version_by_id[BitWrite.OcelotConsole.SDK]}" />
  </ItemGroup>
</Project>
EOF
cat > "$samples_dir/SdkConsumer/Program.cs" <<'EOF'
using BitWrite.OcelotConsole.SDK;

var options = new OcelotConsoleClientOptions
{
    BaseAddress = "http://localhost:5000",
    Environment = "Development",
};

Console.WriteLine(options.BaseAddress);
EOF

echo "Restoring clean SDK consumer"
dotnet restore "$samples_dir/SdkConsumer/SdkConsumer.csproj" \
  --packages "$global_packages" \
  --no-cache \
  --verbosity minimal
dotnet build "$samples_dir/SdkConsumer/SdkConsumer.csproj" \
  --no-restore \
  --configuration "$configuration" \
  --verbosity minimal

echo "Public package validation passed for ${all_package_ids[*]}"
