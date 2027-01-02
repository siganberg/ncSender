// The BitZero panel's own strings. This edition has no translations. What
// reads the same on the AutoZeroAir tab is written once, there.
const TEXT: Record<string, string> = {
  "test": "Touch the probe to the bit to test it",
  "lead.bore": "Touches inside the hole find its center, and that center is the corner of the material.",
  "lead.z": "Z from the flat top of the probe, sitting on top of the material.",
  "lead.edge": "Uses the flat outer side of the probe, like a touch plate. Needs the bit diameter.",
  "steps.overTop": "Lift out, move onto the plate and touch its top",
  "steps.back": "Lift and move back over the corner",
  "start.bore.title": "Lower the bit into the hole.",
  "start.bore.text": "Near the middle is enough. It does not have to be centered.",
  "start.z.title": "Put the bit above the flat top of the probe.",
  "start.z.text": "Anywhere on the flat part, away from the hole.",
  "start.edge.text": "Along its straight side, away from the round corner.",
  "end.bore": "Stays in the middle of the hole when done.",
  "end.xyz": "Stops over X0 Y0, just above the probe. It does not go down to the material.",
};

export const useBitZeroText = () =>
  (key: string, params: Record<string, unknown> = {}) =>
    (TEXT[key] ?? key).replace(/\{(\w+)\}/g, (_, name) => String(params[name] ?? ''));
