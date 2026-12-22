# Bucket Wheel Excavator

A mod for Captain of Industry. It adds an electric bucket wheel excavator, a step above the Mega excavator, and the station it works from.

![Four excavators cut a mine in strips](docs/mine.jpg)

![The crane of the station puts an excavator together](docs/assembly.jpg)

This is a prototype: it works, but the balance will still change.

## The excavator

- About 20 % larger than the Mega excavator, digs about twice as fast, drives 30 % slower.
- Cuts a mine in strips, moving sideways along the rock.
- Loads haul trucks (T3) over its rear boom while it digs. Smaller trucks cannot be assigned to the station. Trucks wait in a line behind it, and the trucks of a station are shared evenly between its excavators.
- Runs on electricity (2 MW), so it needs no fuel. A cable follows it from the station and limits how far it can go.

## The station

One building with a garage, an assembly pad and four slots for substations. Each substation feeds one excavator.

1. Research "Bucket wheel excavator" (after "Mega vehicles") and build the station.
2. Build a substation in one of its slots.
3. Order the excavator at a vehicle depot III. The depot makes its 16 parts.
4. T2 trucks bring the parts to the pad, one per trip, and the crane puts the machine together. This takes 640 kW.
5. Mark the mine and assign haul trucks (T3) to the station, as you would with a mine control tower.

The cable reaches 250 tiles from the station. The orange circle shows the limit. The research "Durable cables" adds 50 tiles per level and has five levels, so the longest cable reaches 500 tiles.

**To remove one excavator**, press "Take apart" in the station window. It drives back, the crane takes it apart, and trucks carry the parts to a vehicle depot III, where they can be stored or recycled. The scrap button of the machine turns it into materials right away.

**To remove everything**, demolish the station. The substations go first, then the excavators and their parts, then the building. "Cancel demolition" in the station window stops this.

## Compatibility

- Game version 0.8.8 or newer.
- Can be added to an existing save. It cannot be removed from a save again.
- Texts are in English and Russian.

## Build

```
powershell -NoProfile -ExecutionPolicy Bypass -File tools/build.ps1            # build into dist/
powershell -NoProfile -ExecutionPolicy Bypass -File tools/build.ps1 -Install   # and copy into the game
powershell -NoProfile -ExecutionPolicy Bypass -File tools/build.ps1 -Pack      # and make the ZIP for a release
```

Needs the game and Visual Studio Build Tools. Blender, Unity and Python are needed only to change the models, textures or icons.

## For developers

[AGENT.md](AGENT.md) (in Russian) explains how the code is organised, what must not be broken and how to check a change.

The repository contains no code and no original assets of the game. The mod uses [Harmony](https://github.com/pardeike/Harmony); its license is in [Libs/0Harmony.LICENSE.txt](Libs/0Harmony.LICENSE.txt).

## License

[MIT](LICENSE). It covers only the original work of the author, not Captain of Industry or other materials of MaFi Games.
