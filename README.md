# Straw Loot Respawn Days Override

A small 7 Days to Die V3.0 dedicated-server and single player mod that lets you force `LootRespawnDays` to any value from 1 to 99 through an XML config file.

v1.1 Update: Fixed bug preventing load on dedicated servers.

## What it does

The vanilla sandbox menu only exposes selected loot respawn values. This mod reads `Config/LootRespawnDaysOverride.xml` and applies the configured value to both `GamePref.LootRespawnDays` and `GameStat.LootRespawnDays` during startup.

The runtime hook corrects the value again if the game rewrites it during startup. A final `GameStartDone` verification confirms the configured value before the server is ready.

## Config

Edit:

```xml
Config/LootRespawnDaysOverride.xml
```

Default:

```xml
<setting name="LootRespawnDaysOverride" value="0" />
```

Values:

```text
0    = disabled; use the game's normal configured value
1-99 = force that exact loot respawn day value
```

Examples:

```xml
<setting name="LootRespawnDaysOverride" value="2" />
```

```xml
<setting name="LootRespawnDaysOverride" value="99" />
```

## EAC note

Dedicated server use is compatible with EAC. 
Single-player and player-hosted use requires EAC disabled.
Clients do not need this mod in a multiplayer scenario.

## Console check

Use server console:

```text
getgamepref LootRespawnDays
getgamestat LootRespawnDays
```

Both should show the configured value once the mod is active.
