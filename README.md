# HornetCloakColor Lite

Local-only fork of [Michael4d45/HornetCloakColor](https://github.com/Michael4d45/HornetCloakColor) (upstream 1.16.1, MIT). Preserves original cloak masks and shader; removes ModMenu, multiplayer and map-icon tinting. Default color: #FFCC00.

## Windows installation

Install BepInEx for Silksong. Remove the original HornetCloakColor plugin and any unneeded menu/multiplayer plugins. Extract the release ZIP into the game directory, keeping the BepInEx/plugins structure. Launch from Steam. To edit the color, close the game and edit BepInEx/config/hornet.cloak.color.lite.cfg (Appearance, Custom Cloak Color).

## Build

The Windows shader bundle is extracted as data from the upstream 1.16.1 distribution, never executed. Build workflow fails if the required resource is missing. Game runtime testing is still required. Original license retained.
