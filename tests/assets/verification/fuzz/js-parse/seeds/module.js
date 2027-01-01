import a, {b as c, "x y" as d} from "./a.js" with {type: "json"};
import * as e from "e";
export * as f from "f"; export {c as default, d as "z"}; export const g = await import("g", {with: {}}), {h, ...i} = import.meta;
export async function* j() { for await (const k of a) yield* k }