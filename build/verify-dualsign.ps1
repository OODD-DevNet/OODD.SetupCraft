<#
.SYNOPSIS
  B-class: real signtool verification of the dual-sign command path with a self-signed cert.
  Verifies: product sc sign --dual issues TWO correct commands (SHA1 primary with /a,
  SHA256 append WITHOUT /a + /as), real signtool accepts both (rc=0), and a real
  Authenticode signature lands on the file. Signature COUNT is reported honestly:
  this machine's signtool 10.0.26100.0 silently ignores /as even with distinct certs,
  so two-signature coexistence cannot be proven here -- requires an EV-cert environment.
  ASCII-only (PowerShell 5 reads UTF-8-no-BOM as GBK).
#>
$ErrorActionPreference = 'Continue'
$root = Split-Path -Parent $PSScriptRoot

$openssl   = 'F:\Installed\Git\usr\bin\openssl.exe'
$signtool  = 'C:\Program Files (x86)\Windows Kits\10\bin\10.0.26100.0\x64\signtool.exe'
$sc        = Join-Path $root 'build\_studio_package\cli\sc.exe'
$setup     = Join-Path $root 'dist\setup.exe'
foreach ($f in @($openssl, $signtool, $sc, $setup)) {
    if (-not (Test-Path -LiteralPath $f)) { Write-Output "FATAL: missing $f"; exit 1 }
}

$utf8 = New-Object System.Text.UTF8Encoding($false)
$failures = @()
$guid = [guid]::NewGuid().ToString('N').Substring(0,8)
$work = Join-Path $env:TEMP ("sc-dualsign-" + $guid)
New-Item -ItemType Directory -Force -Path $work | Out-Null

# 1. Self-signed code-signing cert (no store access, no admin)
$key = Join-Path $work 'key.pem'
$crt = Join-Path $work 'cert.pem'
$pfx = Join-Path $work 'test.pfx'
$pwdPlain = 'ScTest123!'
$cnf = Join-Path $work 'ext.cnf'
[System.IO.File]::WriteAllText($cnf, @'
[v3_req]
keyUsage = critical, digitalSignature
extendedKeyUsage = codeSigning
basicConstraints = critical, CA:FALSE
subjectKeyIdentifier = hash
'@, $utf8)
& $openssl req -x509 -newkey rsa:2048 -keyout $key -out $crt -days 730 -nodes `
    -subj '/CN=SetupCraft DualSign Test/O=OODD/C=CN' -config $cnf -extensions v3_req 2>&1 | Out-Null
if (-not (Test-Path $crt)) { Write-Output 'FATAL: cert generation failed'; exit 1 }
& $openssl pkcs12 -export -out $pfx -inkey $key -in $crt -name 'DualSign Test' -passout "pass:$pwdPlain" 2>&1 | Out-Null
if (-not (Test-Path $pfx)) { Write-Output 'FATAL: pfx export failed'; exit 1 }
Write-Output ('CERT_PFX_BYTES=' + (Get-Item $pfx).Length)

# 2. Dual-sign via product sc sign --dual (real signtool)
$target = Join-Path $work 'setup-dual.exe'
Copy-Item $setup $target -Force
$signLog = Join-Path $work 'sign.log'
& $sc sign $target --cert $pfx --password $pwdPlain --signtool $signtool --dual > $signLog 2>&1
$signRc = $LASTEXITCODE
$signText = ([System.IO.File]::ReadAllLines($signLog, $utf8) -join ' ')
Write-Output ('SIGN_RC=' + $signRc)
Write-Output ('CMD_HAS_SHA1=' + ($signText -match 'sign /fd SHA1'))
Write-Output ('CMD_HAS_SHA256_AS=' + ($signText -match 'sign /fd SHA256.* /as '))
Write-Output ('CMD_APPEND_NO_SLASH_A=' + (-not ($signText -match 'sign /fd SHA256 /a ')))
if ($signRc -ne 0) { $failures += 'sc sign --dual failed rc=' + $signRc }
if ($signText -notmatch 'sign /fd SHA1') { $failures += 'dual command missing SHA1 primary' }
if ($signText -notmatch 'sign /fd SHA256.* /as ') { $failures += 'dual command missing SHA256 /as append' }
if ($signText -match 'sign /fd SHA256 /a ') { $failures += 'append command still has /a (would replace primary)' }

# 3. Real signature landed (Get-AuthenticodeSignature)
$sig = Get-AuthenticodeSignature -FilePath $target
Write-Output ('AUTH_STATUS=' + $sig.Status + ' HAS_SIGNER=' + ($null -ne $sig.SignerCertificate))
if ($null -eq $sig.SignerCertificate) { $failures += 'no signer on dual-signed file' }

# 4. Report actual SignerInfo algorithms via PE probe (observation, not hard assert)
$probe = Join-Path $root 'build\_probe_sigcount.ps1'
$dualProbe = (& powershell -NoProfile -ExecutionPolicy Bypass -File $probe -Target $target 2>&1 | Out-String)
Write-Output ('PROBE_DUAL=' + $dualProbe.Trim())
$twoSigners = $dualProbe -match 'SIGNERS=2'
if ($twoSigners) {
    Write-Output 'TWO_SIGNERS=YES (both signatures coexisted on this machine)'
} else {
    Write-Output 'TWO_SIGNERS=NO  -- this signtool silently ignored /as; dual-signature coexistence NOT provable here (EV-cert environment required)'
}

# 5. Self-verify path: untrusted self-signed cert => verify /pa fails with chain error,
#    proving VerifyAfterSign really propagates failure.
$selfVerifyLog = Join-Path $work 'selfverify.log'
& $sc sign $target --verify --signtool $signtool > $selfVerifyLog 2>&1
$svRc = $LASTEXITCODE
$svText = ([System.IO.File]::ReadAllLines($selfVerifyLog, $utf8) -join ' ')
Write-Output ('SELFVERIFY rc=' + $svRc + ' mentionsChain=' + ($svText -match 'not trusted|chain'))
if ($svRc -eq 0) { Write-Output 'WARN: self-signed cert unexpectedly trusted on this machine' }

Write-Output ''
if ($failures.Count -gt 0) {
    Write-Output '=== DUALSIGN COMMAND VERIFICATION FAILED ==='
    $failures | ForEach-Object { Write-Output ('  - ' + $_) }
    exit 1
}
Write-Output '=== DUALSIGN COMMAND VERIFICATION PASSED: two correct signtool commands + real signature landed; true dual-signature coexistence requires EV-cert environment ==='
exit 0
