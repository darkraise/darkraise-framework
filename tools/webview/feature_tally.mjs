// Lists the JavaScript features a set of scripts uses, through acorn (the pinned dev-only parser feature_tally.py
// installs into artifacts/tools/acorn). Reads JSON from stdin: {"acorn": "<path to acorn.mjs>", "builtins": [names],
// "scripts": [{"page", "kind": "script"|"handler", "source"}]}; writes JSON to stdout: per script its syntax labels,
// free (global) names, member names, member names the page defines (object literal keys, class members) and event names, plus the member names Node exposes on
// the given built-in objects.

import { readFileSync } from 'node:fs';
import { pathToFileURL } from 'node:url';

const input = JSON.parse(readFileSync(0, 'utf8'));
const acorn = await import(pathToFileURL(input.acorn).href);

function builtinMembers(names) {
  const members = new Set();
  const add = target => {
    if (target === undefined || target === null) return;
    for (const key of Object.getOwnPropertyNames(target)) members.add(key);
  };
  for (const name of names) {
    const value = name.split('.').reduce((object, part) => object?.[part], globalThis);
    add(value);
    if (typeof value === 'function') add(value.prototype);
  }
  return [...members].sort();
}

const LOGICAL_ASSIGNMENT = new Set(['&&=', '||=', '??=']);

function patternNames(node, out) {
  if (!node) return;
  switch (node.type) {
    case 'Identifier': out.add(node.name); break;
    case 'ObjectPattern': for (const p of node.properties) patternNames(p.type === 'RestElement' ? p.argument : p.value, out); break;
    case 'ArrayPattern': for (const e of node.elements) patternNames(e, out); break;
    case 'RestElement': patternNames(node.argument, out); break;
    case 'AssignmentPattern': patternNames(node.left, out); break;
  }
}

function analyse(script) {
  const syntax = new Set();
  const declared = new Set(script.kind === 'handler' ? ['event'] : []);
  const referenced = new Set();
  const members = new Set();
  const defined = new Set();
  const events = new Set();
  let ast;
  try {
    ast = acorn.parse(script.source, {
      ecmaVersion: 'latest',
      sourceType: 'script',
      allowReturnOutsideFunction: script.kind === 'handler',
      allowHashBang: true,
      locations: false,
    });
  } catch (error) {
    return { page: script.page, kind: script.kind, error: String(error.message) };
  }
  if (script.source.startsWith('#!')) syntax.add('hashbang');

  const functionDepth = [];
  const keyName = (key, computed) => {
    if (!computed && key.type === 'Identifier') return key.name;
    if (key.type === 'Literal' && typeof key.value === 'string') return key.value;
    return null;
  };

  function visit(node, parent) {
    if (!node || typeof node.type !== 'string') return;
    syntax.add(node.type);
    switch (node.type) {
      case 'FunctionDeclaration':
      case 'FunctionExpression':
      case 'ArrowFunctionExpression':
        if (node.async) syntax.add('async function');
        if (node.generator) syntax.add(node.async ? 'async generator' : 'generator');
        if (node.id) declared.add(node.id.name);
        for (const p of node.params) patternNames(p, declared);
        functionDepth.push(node.async);
        for (const p of node.params) visitPattern(p);
        visit(node.body, node);
        functionDepth.pop();
        return;
      case 'ClassDeclaration':
      case 'ClassExpression':
        if (node.id) declared.add(node.id.name);
        visit(node.superClass, node);
        visit(node.body, node);
        return;
      case 'VariableDeclaration':
        syntax.add(node.kind);
        for (const d of node.declarations) {
          patternNames(d.id, declared);
          visitPattern(d.id);
          visit(d.init, d);
        }
        return;
      case 'CatchClause':
        patternNames(node.param, declared);
        visit(node.body, node);
        return;
      case 'LabeledStatement':
        visit(node.body, node);
        return;
      case 'BreakStatement':
      case 'ContinueStatement':
        return;
      case 'Identifier':
        referenced.add(node.name);
        return;
      case 'MemberExpression': {
        visit(node.object, node);
        const name = keyName(node.property, node.computed);
        if (name !== null) members.add(name);
        if (node.computed) visit(node.property, node);
        if (node.optional) syntax.add('optional chaining');
        return;
      }
      case 'AssignmentExpression':
        if (LOGICAL_ASSIGNMENT.has(node.operator)) syntax.add('logical assignment');
        syntax.add(`operator ${node.operator}`);
        if (node.left.type === 'Identifier') referenced.add(node.left.name);
        else if (node.left.type === 'MemberExpression') visit(node.left, node);
        else visitPattern(node.left);
        visit(node.right, node);
        return;
      case 'BinaryExpression':
      case 'LogicalExpression':
        syntax.add(`operator ${node.operator}`);
        if (node.left.type === 'PrivateIdentifier') syntax.add('private name');
        break;
      case 'UnaryExpression':
      case 'UpdateExpression':
        syntax.add(`operator ${node.operator}`);
        break;
      case 'Property':
        if (node.kind === 'get' || node.kind === 'set') syntax.add(`accessor ${node.kind}`);
        if (node.method) syntax.add('method shorthand');
        if (node.shorthand) syntax.add('shorthand property');
        if (node.computed) syntax.add('computed key');
        {
          const name = keyName(node.key, node.computed);
          if (name !== null && parent?.type === 'ObjectExpression') defined.add(name);
        }
        if (node.computed) visit(node.key, node);
        visit(node.value, node);
        return;
      case 'MethodDefinition':
      case 'PropertyDefinition': {
        if (node.type === 'PropertyDefinition') syntax.add('class field');
        if (node.static) syntax.add('static member');
        if (node.key.type === 'PrivateIdentifier') syntax.add('private name');
        const name = keyName(node.key, node.computed);
        if (name !== null) defined.add(name);
        if (node.computed) visit(node.key, node);
        visit(node.value, node);
        return;
      }
      case 'StaticBlock': syntax.add('static block'); break;
      case 'PrivateIdentifier': syntax.add('private name'); return;
      case 'YieldExpression': syntax.add('generator'); break;
      case 'AwaitExpression':
        if (functionDepth.length === 0) syntax.add('top-level await');
        break;
      case 'TaggedTemplateExpression': syntax.add('tagged template'); break;
      case 'WithStatement': syntax.add('with'); break;
      case 'ImportDeclaration':
      case 'ExportAllDeclaration':
      case 'ImportExpression':
        syntax.add('module import');
        break;
      case 'ExportNamedDeclaration':
        syntax.add(node.source ? 'module import' : 'module');
        break;
      case 'ExportDefaultDeclaration': syntax.add('module'); break;
      case 'MetaProperty': syntax.add(`${node.meta.name}.${node.property.name}`); return;
      case 'NewExpression':
        if (node.callee.type === 'Identifier' && node.callee.name === 'Function') syntax.add('new Function');
        break;
      case 'CallExpression': {
        if (node.optional) syntax.add('optional chaining');
        const callee = node.callee;
        const method = callee.type === 'MemberExpression' ? keyName(callee.property, callee.computed) : null;
        if ((method === 'addEventListener' || method === 'removeEventListener')
          && node.arguments[0]?.type === 'Literal' && typeof node.arguments[0].value === 'string') {
          events.add(node.arguments[0].value);
        }
        break;
      }
      case 'Literal':
        if (node.regex) {
          syntax.add('regexp literal');
          for (const flag of node.regex.flags) syntax.add(`regexp flag ${flag}`);
        }
        if (node.bigint !== undefined) syntax.add('bigint');
        if (typeof node.raw === 'string' && /^[0-9.]/.test(node.raw) && node.raw.includes('_')) syntax.add('numeric separator');
        return;
    }
    for (const key of Object.keys(node)) {
      if (key === 'type' || key === 'start' || key === 'end') continue;
      const value = node[key];
      if (Array.isArray(value)) for (const child of value) visit(child, node);
      else if (value && typeof value.type === 'string') visit(value, node);
    }
  }

  function visitPattern(node) {
    if (!node) return;
    switch (node.type) {
      case 'Identifier': return;
      case 'ObjectPattern':
        syntax.add('destructuring');
        for (const p of node.properties) {
          if (p.type === 'RestElement') { syntax.add('rest element'); visitPattern(p.argument); continue; }
          if (p.computed) visit(p.key, p);
          visitPattern(p.value);
        }
        return;
      case 'ArrayPattern':
        syntax.add('destructuring');
        for (const e of node.elements) visitPattern(e);
        return;
      case 'RestElement': syntax.add('rest element'); visitPattern(node.argument); return;
      case 'AssignmentPattern': syntax.add('default value'); visitPattern(node.left); visit(node.right, node); return;
      case 'MemberExpression': visit(node, null); return;
    }
  }

  visit(ast, null);
  const globals = [...referenced].filter(name => !declared.has(name)).sort();
  return {
    page: script.page,
    kind: script.kind,
    syntax: [...syntax].sort(),
    globals,
    declared: [...declared].sort(),
    members: [...members].sort(),
    definedMembers: [...defined].sort(),
    events: [...events].sort(),
  };
}

const result = {
  builtinMembers: builtinMembers(input.builtins),
  scripts: input.scripts.map(analyse),
};
process.stdout.write(JSON.stringify(result));
