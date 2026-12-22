# Changelog

## 0.2.2

- Bucket wheel excavators load only haul trucks (T3), diesel or hydrogen. Smaller trucks can no longer be assigned to the station; those that already are become free trucks.

## 0.2.1

- "Durable cables" adds 50 tiles per level instead of 25, up to 500 tiles in total.
- None of its levels needs space points.
- Fixed: an excavator that waited for a truck with rock on board got stuck in "Clearing excavator" when it was sent back or its station was demolished. One that is stuck in a save goes on by itself.

## 0.2.0

First version in this repository.

- Electric bucket wheel excavator that digs in strips and loads a line of trucks.
- Station with a garage, an assembly pad with a crane and four slots for substations.
- Excavators are ordered at a vehicle depot III, delivered in 16 parts and assembled at the station. The assembly takes 640 kW.
- Power cable on the ground, with a reach of 250 tiles.
- Research "Durable cables": five levels, +50 m of reach each.
- Trucks of a station are shared evenly between its excavators.
- The station can be demolished in one go: substations first, then the excavators and their parts, then the building.
