import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import path from "node:path";
import { fileURLToPath } from "node:url";
import test from "node:test";

const testDir = path.dirname(fileURLToPath(import.meta.url));
const cssPath = path.resolve(testDir, "../styles/app.css");
const css = (await readFile(cssPath, "utf8")).replace(/\/\*[\s\S]*?\*\//g, "");

function parseRules(source) {
  return [...source.matchAll(/([^{}]+)\{([^{}]*)\}/g)].flatMap((match) => {
    const declarations = Object.fromEntries(
      match[2]
        .split(";")
        .map((declaration) => declaration.trim())
        .filter(Boolean)
        .map((declaration) => {
          const separator = declaration.indexOf(":");
          return [
            declaration.slice(0, separator).trim().toLowerCase(),
            declaration.slice(separator + 1).trim(),
          ];
        }),
    );

    const selectors = match[1]
      .split(",")
      .map((selector) => selector.trim())
      .filter((selector) => !selector.startsWith("@"));

    return selectors.length > 0 ? [{ selectors, declarations }] : [];
  });
}

function mediaBody(source, query) {
  const [feature, value] = query.split(":").map((part) => part.trim());
  const header = new RegExp(`@media\\s*\\(\\s*${feature}\\s*:\\s*${value}\\s*\\)\\s*\\{`, "i").exec(source);
  assert.ok(header, `missing @media (${query}) block`);

  const open = header.index + header[0].lastIndexOf("{");
  let depth = 1;
  for (let index = open + 1; index < source.length; index += 1) {
    if (source[index] === "{") depth += 1;
    if (source[index] === "}" && --depth === 0) return source.slice(open + 1, index);
  }

  assert.fail(`unclosed @media (${query}) block`);
}

function ruleFor(rules, selector) {
  return rules.find((rule) => rule.selectors.includes(selector));
}

function declaration(rules, selector, property) {
  return ruleFor(rules, selector)?.declarations[property]?.replace(/\s*!important\s*$/i, "");
}

test("keyboard focus indicators cover native and ARIA controls", () => {
  const rules = parseRules(css);
  const focusSelectors = [
    "button:focus-visible",
    "input:focus-visible",
    "textarea:focus-visible",
    "select:focus-visible",
    "a[href]:focus-visible",
    "[tabindex]:focus-visible",
    '[role="tab"]:focus-visible',
    '[role="button"]:focus-visible',
    '[role="menuitem"]:focus-visible',
  ];
  const focusRule = rules.find((rule) => focusSelectors.every((selector) => rule.selectors.includes(selector)));

  assert.ok(focusRule, "all common interactive controls need a :focus-visible rule");
  assert.equal(focusRule.declarations.outline, "var(--ch-focus-width) solid var(--ch-focus)");
  assert.equal(focusRule.declarations["outline-offset"], "var(--ch-focus-offset)");

  const suppressedComposerFocus = rules.find((rule) =>
    rule.selectors.some((selector) => [".composer textarea:focus", ".composer textarea:focus-visible"].includes(selector))
      && rule.declarations.outline === "none",
  );
  assert.equal(suppressedComposerFocus, undefined, "the composer must not remove the textarea keyboard ring");
});

test("Windows forced colors keep focus, fields, buttons, and disabled controls distinguishable", () => {
  const forcedColors = parseRules(mediaBody(css, "forced-colors: active"));
  const focusSelectors = [
    "button:focus-visible",
    "input:focus-visible",
    "textarea:focus-visible",
    "select:focus-visible",
    "a[href]:focus-visible",
    "[tabindex]:focus-visible",
    '[role="tab"]:focus-visible',
    '[role="button"]:focus-visible',
    '[role="menuitem"]:focus-visible',
  ];
  const forcedFocus = forcedColors.find((rule) => focusSelectors.every((selector) => rule.selectors.includes(selector)));

  assert.ok(forcedFocus, "forced colors must use a system-color keyboard ring for every focus target");
  assert.match(forcedFocus.declarations.outline ?? "", /Highlight/i);
  assert.equal(forcedFocus.declarations["outline-offset"], "2px");

  assert.equal(declaration(forcedColors, ".composer", "background-color"), "Field");
  assert.equal(declaration(forcedColors, ".composer", "color"), "FieldText");
  assert.equal(declaration(forcedColors, ".composer", "border-color"), "ButtonText");

  assert.equal(declaration(forcedColors, "textarea", "background-color"), "Field");
  assert.equal(declaration(forcedColors, "textarea", "color"), "FieldText");

  const placeholder = ruleFor(forcedColors, ".composer-row textarea::placeholder");
  assert.equal(placeholder?.declarations.color, "GrayText");

  const buttons = ruleFor(forcedColors, "button");
  assert.ok(buttons?.selectors.includes('[role="button"]'), "ARIA buttons also need a forced-colors surface");
  assert.equal(declaration(forcedColors, "button", "background-color"), "ButtonFace");
  assert.equal(declaration(forcedColors, "button", "color"), "ButtonText");

  assert.equal(declaration(forcedColors, "button:disabled", "color"), "GrayText");
  assert.equal(declaration(forcedColors, "button:disabled", "border-color"), "GrayText");
});
