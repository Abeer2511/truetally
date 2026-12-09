<#
.SYNOPSIS
    Runs the monthly backup restore test under the truetally-svc account (runbooks section 11).
#>
[CmdletBinding()]
param(
    [PSCredential]$Credential
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$exePath = 'C:\TrueTally\app\TrueTally.Api.exe'
if (-not (Test-Path $exePath)) {
    throw "TrueTally executable was not found at '$exePath'. Deploy the application first."
}

if ($null -eq $Credential) {
    $userAccount = "$env:COMPUTERNAME\truetally-svc"
    $securePassword = Read-Host -AsSecureString "Enter password for $userAccount"
    if ($null -eq $securePassword -or $securePassword.Length -eq 0) {
        throw 'A non-empty password for truetally-svc is required.'
    }

    $Credential = [PSCredential]::new($userAccount, $securePassword)
}

if ($null -eq $Credential -or [string]::IsNullOrWhiteSpace($Credential.UserName) -or $null -eq $Credential.Password -or $Credential.Password.Length -eq 0) {
    throw 'Credentials with a non-empty password for truetally-svc are required.'
}

$domain = $env:COMPUTERNAME
$userName = $Credential.UserName
if ($Credential.UserName -match '^([^\\]+)\\(.+)$') {
    $domain = if ($Matches[1] -eq '.') { $env:COMPUTERNAME } else { $Matches[1] }
    $userName = $Matches[2]
}

$psi = [System.Diagnostics.ProcessStartInfo]::new()
$psi.FileName = $exePath
$psi.Arguments = '--environment Production --task restore-test'
$psi.WorkingDirectory = Split-Path -Parent $exePath
$psi.Domain = $domain
$psi.UserName = $userName
$psi.Password = $Credential.Password
$psi.LoadUserProfile = $true
$psi.UseShellExecute = $false
$psi.CreateNoWindow = $true
$psi.RedirectStandardOutput = $true
$psi.RedirectStandardError = $true

$process = [System.Diagnostics.Process]::Start($psi)
if ($null -eq $process) {
    throw 'Failed to launch TrueTally restore-test process.'
}

try {
    $stdoutTask = $process.StandardOutput.ReadToEndAsync()
    $stderrTask = $process.StandardError.ReadToEndAsync()
    $process.WaitForExit()
    $stdout = $stdoutTask.GetAwaiter().GetResult()
    $stderr = $stderrTask.GetAwaiter().GetResult()
    $exitCode = $process.ExitCode
}
finally {
    $process.Dispose()
}

if (-not [string]::IsNullOrWhiteSpace($stdout)) {
    Write-Output $stdout.TrimEnd()
}

if (-not [string]::IsNullOrWhiteSpace($stderr)) {
    [Console]::Error.WriteLine($stderr.TrimEnd())
}

if ($exitCode -ne 0) {
    throw "restore-test failed with exit code $exitCode."
}

if ([string]::IsNullOrWhiteSpace($stdout) -or $stdout -notmatch 'Restore test passed') {
    throw 'restore-test exited 0 without printing expected confirmation ("Restore test passed").'
}
