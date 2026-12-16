#requires -Version 7.4
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$root = Split-Path -Parent $PSScriptRoot
$commit = git.exe -C $root rev-parse HEAD
$work = Join-Path $root ("TestResults/delivery-" + [Guid]::NewGuid().ToString('N'))
$package = Join-Path $work 'package'
$source = Join-Path $work 'source.zip'
$zip = Join-Path $work "Graduation-$($commit.Substring(0, 12)).zip"
New-Item -ItemType Directory -Path $work | Out-Null
git.exe -C $root archive --format=zip --output=$source $commit -- Graduation.sln README.md src tests tools database third_party .scratch/graduation 工单总览.md 毕设报名管理系统_完整设计方案.md 设计图 要求文档
[IO.Compression.ZipFile]::ExtractToDirectory($source, $package)
$build = Join-Path $work 'build'
[IO.Compression.ZipFile]::ExtractToDirectory($source, $build)
Push-Location $build
$previous = $env:ConnectionStrings__Graduation
try {
    $env:ConnectionStrings__Graduation = ''
    foreach ($project in Get-ChildItem src,tests -Recurse -Filter *.csproj) {
        if (!(Test-Path (Join-Path $project.DirectoryName 'packages.lock.json'))) { throw "缺少锁文件 $project" }
    }
    dotnet restore Graduation.sln --locked-mode
    dotnet build Graduation.sln -c Release --no-restore -p:DebugType=None
    dotnet run --project tests/Graduation.Tests -c Release --no-build
    dotnet run --project tests/Graduation.Tests -c Release --no-build -- --roles-http
    dotnet run --project tests/Graduation.Tests -c Release --no-build -- --menu-http
    ./tests/Test-DeploymentPlan.ps1
    ./tools/Initialize-AuthDatabase.ps1 -Plan Graduation_Demo
    dotnet publish src/Graduation.Web -c Release --no-build -p:DebugType=None -o "$package/web"
    if (Get-ChildItem "$package/web" -Recurse -Include '*.pdb','Graduation.Tests*') { throw '发布目录不得包含调试符号或测试宿主。' }
    $commit | Set-Content "$package/COMMIT.txt"
    [IO.Compression.ZipFile]::CreateFromDirectory($package, $zip)
    Get-FileHash -LiteralPath $zip | Format-List Path,Hash
} finally {
    $env:ConnectionStrings__Graduation = $previous
    Pop-Location
}
