# Read only synthetic test logs. No game, plugin or test assembly is loaded.
# The independent implementation follows the draws in DarakSchedule. Reject a
# changed schedule or a partial run before reporting a confidence bound.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $TrialLog,
    [Parameter(Mandatory)][string] $PlagueLog,
    [ValidateNotNullOrEmpty()][string] $IncidentLog,
    [switch] $InProgress
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$routes = 3 * 3 * 4
$perRoute = 160
$total = $routes * $perRoute
$seen = [System.Collections.Generic.HashSet[int]]::new()

function Get-ComponentDelay([Random] $Random) {
    switch ($Random.Next(4)) {
        0 { return 0 }
        1 { return $Random.Next(1, 58) }
        2 { return $Random.Next(286, 323) }
        3 { return $Random.Next(293, 300) }
    }
}

function Get-DarakTrial([int] $Seed, [bool] $Observed = $false) {
    $rng = [Random]::new($Seed)
    $three = $rng.Next(3)
    $five = $rng.Next(3)
    $seven = $rng.Next(4)
    # Skip the two prediction depths.
    [void] $rng.Next(1, 6)
    [void] $rng.Next(6, 19)
    $plague = $rng.Next(2) -eq 0
    $fault = $rng.Next(2) -eq 0
    [void] $rng.Next(2) # Throw animation layer
    $noTarget = $rng.Next(2) -eq 0
    $ranged = $rng.Next(2) -eq 0
    $parry = $rng.Next(2) -eq 0
    $clockGap = $rng.Next(4) -eq 0
    $body = $block = 0
    if (!$clockGap) {
        $body = Get-ComponentDelay $rng
        $block = Get-ComponentDelay $rng
    }
    $head = Get-ComponentDelay $rng
    $controller = Get-ComponentDelay $rng
    $action = Get-ComponentDelay $rng
    $character = Get-ComponentDelay $rng
    $list = Get-ComponentDelay $rng
    $physics = Get-ComponentDelay $rng
    $flags = Get-ComponentDelay $rng
    $receiver = Get-ComponentDelay $rng
    [void] $rng.Next(20, 41) # First tick of the empty native action layers
    [void] $rng.Next(1, 18)
    $throwEnd = $rng.Next(292, 310)
    $extra = [Random]::new($Seed -bxor 0x41ef29)
    $npc = $minion = 0
    if ($extra.Next(3) -eq 0) { $npc = $extra.Next(1, 318) }
    if (!$block -and (!$body -or !$head)) { $minion = $extra.Next(0, 312) }
    elseif (!$npc) { $minion = $extra.Next(0, 286) }
    $marker = ''
    if ($Observed) {
        # All original random draws are consumed, but both parts are already
        # bound at the ordinary split and the third peer stays through tick 31.
        $plague = $clockGap = $false
        $body = $head = $block = $controller = $action = $physics = 0
        $character = $list = $flags = $receiver = $npc = $minion = 0
        $marker = ' incident=True'
    }

    # Walk the ticks instead of reusing the simulation's min/max expressions.
    for ($wake = 296; $wake -le 322; ++$wake) {
        if ($wake -lt $throwEnd -or $wake -lt $head -or $wake -lt $controller -or
            $wake -lt $action -or $wake -lt $physics -or $wake -lt $npc) { continue }
        $ready = $wake -ge $character -and $wake -ge $list -and $wake -ge $flags -and $wake -ge $receiver
        if ($ready -or $wake -ge $block) { break }
    }
    if ($wake -gt 322) { throw "No landing for seed $Seed" }
    $wake += [int] $fault
    $target = $wake
    while ($target -lt $character -or $target -lt $list -or $target -lt $flags -or $target -lt $receiver) {
        ++$target
    }
    $cast = $rng.Next(330, 347)
    [void] $rng.Next(350, 414) # Contact
    $kill = $rng.Next(515, 545)
    $last = $kill + $rng.Next(1, 48)
    $cut = switch ($rng.Next(5)) {
        0 { 0 }
        1 { $rng.Next(21, 44) }
        2 { $rng.Next(280, 301) }
        3 { $rng.Next(($wake - 4), ($target + 2)) }
        4 { $rng.Next($cast, ($kill + 1)) }
    }
    if ($Observed -and $cut -le 31) { $cut = 32 + $cut % 12 }
    $resume = [Math]::Min([int] $last, $cut + $rng.Next(1, 52))
    $band = if (!$cut) { 0 } elseif ($cut -lt 280) { 1 } elseif ($cut -lt $cast) { 2 } else { 3 }
    $airHits = 0
    for ($tick = 0; $tick -le 31; ++$tick) {
        if ($tick -lt $body -or $tick -lt $block -or ($tick -gt 0 -and $tick -lt $npc)) { continue }
        $airHits = if ($cut -le 31 -and $resume -gt 31) { 2 } else { 3 }
        break
    }
    $coordinator = if ($plague) { 'plague' } else { 'trial' }
    $frames = $last + 4
    $line = "PASS seed=$Seed order=$three/$five/$seven cut=$cut..$resume wake=$wake targetable=$target " +
        "body=$body head=$head block=$block cc=$controller action=$action physics=$physics char=$character " +
        "list=$list flags=$flags receiver=$receiver npc=$npc minion=$minion fault=$fault clockGap=$clockGap " +
        "coordinator=$coordinator airHits=$airHits$marker frames=$frames elapsedMs="
    [pscustomobject]@{
        Line = $line
        Route = ($three * 3 + $five) * 4 + $seven
        Order = $three
        Band = $band
        Coordinator = $coordinator
        Frames = $frames
        Replayed = $resume - $cut
        AirHits = $airHits
        Flags = [ordered]@{
            faults = $fault
            clockGaps = $clockGap
            npcDelays = $npc -gt 0
            minionDelays = $minion -gt 0
            spawnRetries = !$Observed -and $Seed % 2 -eq 0
            logFaults = !$Observed -and ($Seed -band 2) -eq 0
            headLocks = ($Seed -band 24) -ne 0
            bodyLocks = ($Seed -band 32) -ne 0
            plague = $plague
            parry = $parry
            noTarget = $noTarget
            volleys = $ranged -and !$noTarget
        }
    }
}

function Test-DarakCohort([string] $File, [string] $Variant) {
    $observed = $Variant -ceq 'incident'
    $coordinator = if ($observed) { 'trial' } else { $Variant }
    $lines = @(Get-Content -LiteralPath $File -Encoding UTF8)
    if (!$lines.Count -or $lines[0] -cnotmatch '^SEEDS ([0-9]+(?:,[0-9]+)*)$') {
        throw "Missing $Variant seed list"
    }
    $seeds = [int[]] ($Matches[1] -split ',')
    if ($seeds.Length -ne $total) { throw "Expected $total seeds for $Variant" }
    foreach ($seed in $seeds) {
        if ($seed -lt 1000000 -or $seed -ge [int]::MaxValue -or !$seen.Add($seed)) {
            throw "Out-of-range or repeated seed $seed"
        }
    }
    $row = 1
    $frames = $replayed = $done = 0
    $byRoute = [int[]]::new($routes)
    $orders = [int[]]::new(3)
    $losses = [int[]]::new(6)
    $cuts = [int[]]::new(4)
    $hits = [int[]]::new(4)
    $sums = [ordered]@{}
    foreach ($seed in $seeds) {
        if ($row -ge $lines.Count -and $InProgress) { break }
        $plan = Get-DarakTrial $seed $observed
        if ($plan.Route -ne $done % $routes -or $plan.Coordinator -cne $coordinator -or
            ($observed -and $plan.AirHits -ne 3)) {
            throw "Wrong encounter or route for $Variant seed $seed"
        }
        if ($row -ge $lines.Count -or $lines[$row] -cnotmatch ' elapsedMs=([1-9][0-9]*)$' -or
            [int] $Matches[1] -ge 35000 -or $lines[$row] -cne ($plan.Line + $Matches[1])) {
            throw "Missing or invalid result for $Variant seed $seed at line $($row + 1)"
        }
        ++$row
        ++$done
        ++$byRoute[$plan.Route]
        ++$orders[$plan.Order]
        ++$losses[$seed % 6]
        ++$cuts[$plan.Band]
        ++$hits[$plan.AirHits]
        $frames += $plan.Frames
        $replayed += $plan.Replayed
        foreach ($name in $plan.Flags.Keys) {
            $sums[$name] = [int] $sums[$name] + [int] $plan.Flags[$name]
        }
        if ($done % 16 -eq 0) {
            if ($row -ge $lines.Count -and $InProgress) { break }
            if ($row -ge $lines.Count -or $lines[$row] -cne "Sample $done/$total failures=0") {
                throw "Missing or invalid checkpoint after $Variant case $done"
            }
            ++$row
        }
    }
    $complete = $false
    if ($done -eq $total -and $row -lt $lines.Count) {
        if (@($byRoute -ne $perRoute).Length) { throw "Unbalanced routes for $Variant" }
        $flags = ($sums.Keys | ForEach-Object { "$_=$($sums[$_])" }) -join ' '
        $expected = "SUMMARY cases=$total failures=0 frames=$frames replayed=$replayed routes=$routes " +
            "orders=$($orders -join ',') $flags targetLoss=$($losses -join ',') cuts=$($cuts -join ',')"
        if ($lines[$row] -cne $expected) { throw "Summary disagreement for $Variant" }
        ++$row
        $complete = $true
    }
    if ($row -ne $lines.Count -or (!$complete -and !$InProgress)) {
        throw "Incomplete or extra records for $Variant"
    }
    [pscustomobject]@{
        Variant = $Variant
        Complete = $complete
        Passed = $done
        Frames = $frames
        Replayed = $replayed
        NoControllerAt31 = $hits[0]
        TwoHitsAt31 = $hits[2]
        ThreeHitsAt31 = $hits[3]
    }
}

$trial = Test-DarakCohort $TrialLog 'trial'
$plague = Test-DarakCohort $PlagueLog 'plague'
$incident = if ($IncidentLog) { Test-DarakCohort $IncidentLog 'incident' }
$trial
$plague
if ($incident) { $incident }
if (!$InProgress -and $trial.Complete -and $plague.Complete) {
    # One-sided exact binomial lower bound for zero failures with a Bonferroni
    # correction. Applies only to independent draws from each fixed simulation.
    $groups = 2 * $routes
    $bound = [Math]::Pow(0.05 / $groups, 1.0 / $perRoute)
    Write-Output ("Simulation only. {0} groups x {1} cases. Simultaneous 95% lower bound {2:P2}" -f
        $groups, $perRoute, $bound)
    if ($incident -and $incident.Complete) {
        # Keep the third profile distinct, including in the joint correction.
        $observedBound = [Math]::Pow(0.05 / $routes, 1.0 / $perRoute)
        $combined = $groups + $routes
        $jointBound = [Math]::Pow(0.05 / $combined, 1.0 / $perRoute)
        Write-Output ("Observed start only. {0} groups x {1} cases. Simultaneous 95% lower bound {2:P2}" -f
            $routes, $perRoute, $observedBound)
        Write-Output ("All simulations. {0} groups x {1} cases. Simultaneous 95% lower bound {2:P2}" -f
            $combined, $perRoute, $jointBound)
    }
}
