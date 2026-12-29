#requires -Version 7.2
# A real paused colony trial. Skill events (e.g. unlocked hats) can persist.
[CmdletBinding()]
param([Parameter(Mandatory)][int]$Dupe,
      [string]$Server = "$PSScriptRoot/../artifacts/McpTool/OniStudio.Mcp.exe")
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/OniLiveClient.ps1"
$who = @{dupe=$Dupe}
function Read-Tree { Invoke-Serial skill_tree $who }
function Read-Trial([string]$Stage) {
    $t = Read-Tree
    $skill = $t.skills | Where-Object id -eq Farming1
    $farm = Invoke-Serial attribute_sources ($who + @{attribute='Botanist'})
    [pscustomobject]@{
        stage=$Stage; points=$t.points; morale=$t.morale; need=$t.expectation
        learned=$skill.mastered; grant=$skill.granted; icon=$skill.grantIcon; heart=$skill.showsHeart
        botany=$farm.effective; level=$farm.level; perks=($skill.activePerks -join ',')
    }
}
try {
    Initialize-Client
    if (!(Invoke-Serial session_status).paused) { throw 'Pause a test colony first.' }
    $original = Read-Tree
    $first = $original.skills | Where-Object id -eq Farming1
    if (!$first -or $first.mastered -or $first.granted -or $first.aptitude -ne 0) {
        throw 'For this trial select an organic duplicant with no Farming aptitude or Farming I mastery.'
    }
    $skillArgs = $who + @{skill=$first.id}
    $groupArgs = $who + @{group=$first.skillGroup}
    $base = Read-Trial 'initial'
    $base
    try {
        $null = Invoke-Serial set_skill_points ($who + @{points=($original.earned + 1)})
        $null = Invoke-Serial set_interest ($groupArgs + @{aptitude=1})
        $null = Invoke-Serial learn_skill $skillArgs
        $learned = Read-Trial 'learned'
        $learned
        $null = Invoke-Serial set_interest ($groupArgs + @{aptitude=10})
        $boost = Read-Trial 'aptitude 10'
        $boost
        $null = Invoke-Serial unlearn_skill $skillArgs
        $null = Invoke-Serial grant_skill $skillArgs
        $free = Read-Trial 'granted'
        $free
        if (!$learned.heart -or $learned.points -ne $base.points -or $learned.morale -ne $base.morale + 1 -or
            $learned.need -ne $base.need + 1 -or $boost.morale -ne $base.morale + 10 -or $boost.need -ne $learned.need -or
            !$free.grant -or !$free.icon -or $free.heart -or $free.points -ne $base.points + 1 -or
            $free.morale -ne $base.morale -or $free.need -ne $base.need -or !$learned.perks -or
            $learned.perks -ne $free.perks -or $learned.botany -ne $free.botany -or $learned.botany -le $base.botany -or
            $learned.level -ne $base.level) { throw 'Skill, perk, point or morale result differs from the installed model.' }
    } finally {
        if (((Read-Tree).skills | Where-Object id -eq Farming1).mastered) { $null = Invoke-Serial unlearn_skill $skillArgs }
        $null = Invoke-Serial set_interest ($groupArgs + @{aptitude=$first.aptitude})
        $null = Invoke-Serial set_skill_experience ($who + @{experience=$original.experience})
        $after = Read-Trial 'restored'
        $after
        if ((Read-Tree).experience -ne $original.experience -or
            (Compare-Object $base $after -Property points,morale,need,learned,grant,heart,botany,level,perks)) {
            throw 'Check the restored XP, skill and attributes.'
        }
    }
} finally { Close-Client }
