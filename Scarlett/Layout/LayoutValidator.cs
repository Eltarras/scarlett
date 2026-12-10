using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Scarlett.Layout
{
    /// <summary>
    /// Checks a theme's layouts, templates and token sections against <see cref="LayoutCatalog"/> before anything is
    /// built from them (docs/layout-renderer.md, "Loading and validating a package"). Errors stop a layout from being
    /// used; warnings don't, so a newer optional field doesn't break an older Scarlett. Controller reachability is
    /// checked here from the named moves only; the spatial check needs the screen laid out and comes with the renderer.
    /// </summary>
    internal static class LayoutValidator
    {
        private static readonly Regex ColorLiteral = new("^#([0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})$", RegexOptions.CultureInvariant);
        private static readonly Regex StarLength = new(@"^([0-9]+(\.[0-9]+)?)?\*$", RegexOptions.CultureInvariant);

        /// <summary>Checks everything a loaded theme will use: its definitions, every layout and every template.</summary>
        public static List<LayoutProblem> Validate(LoadedTheme theme)
        {
            var problems = new List<LayoutProblem>();
            foreach (var package in theme.Packages) ValidateDefinition(package.Definition, problems);
            var templates = theme.TemplateNames;
            foreach (var layout in theme.Layouts.Values) problems.AddRange(ValidateLayout(layout, templates));
            foreach (var template in theme.Templates.Values) problems.AddRange(ValidateTemplate(template, templates));
            return problems;
        }

        // ── theme.json ───────────────────────────────────────────────────────

        /// <summary>Checks a theme.json: its version, its token sections and what its templates and layouts name.</summary>
        public static void ValidateDefinition(ThemeDefinition definition, List<LayoutProblem> problems)
        {
            string file = definition.File;
            if (definition.ApiVersion is not int api)
                problems.Add(LayoutProblem.Error(file, "$.apiVersion", $"theme.json doesn't say which theme API it is written for. Add \"apiVersion\": {LayoutLimits.ApiVersion}."));
            else if (api != LayoutLimits.ApiVersion)
                problems.Add(LayoutProblem.Error(file, "$.apiVersion", $"This Scarlett reads theme API version {LayoutLimits.ApiVersion}, not {api}."));

            foreach (var (section, tokens) in definition.Tokens)
            {
                string sectionPath = "$." + section;
                if (!LayoutCatalog.TokenSections.TryGetValue(section, out var kind))
                {
                    problems.Add(LayoutProblem.Warning(file, sectionPath,
                        $"\"{section}\" isn't a token section this version of Scarlett reads, so it is ignored. The sections are {List(LayoutCatalog.TokenSections.Keys)}."));
                    continue;
                }
                foreach (var (name, value) in tokens)
                {
                    string path = sectionPath + "." + name;
                    if (!LayoutCatalog.Tokens.TryGetValue(name, out var tokenKind) || tokenKind != kind)
                    {
                        problems.Add(LayoutProblem.Error(file, path, $"\"{name}\" isn't a {Describe(kind)} token.{Hint(name, kind)}"));
                        continue;
                    }
                    bool fits = kind == TokenKind.Color ? value.IsString && ColorLiteral.IsMatch(value.Text!) : value.IsNumber && value.Number >= 0;
                    if (!fits)
                        problems.Add(LayoutProblem.Error(file, path, kind == TokenKind.Color
                            ? $"A color token's value is \"#RRGGBB\" or \"#AARRGGBB\", not {value.Describe()}."
                            : $"A {Describe(kind)} token's value is a number of zero or more, not {value.Describe()}."));
                }
            }

            foreach (var (name, source) in definition.Templates)
            {
                if (source == ThemeDefinition.BuiltIn && !LayoutCatalog.BuiltInTemplates.Contains(name, StringComparer.Ordinal))
                    problems.Add(LayoutProblem.Error(file, "$.templates." + name,
                        $"Scarlett has no built-in template named \"{name}\". The built-in ones are {List(LayoutCatalog.BuiltInTemplates)}; give a file for any other."));
            }

            foreach (var surface in definition.Layouts.Keys)
            {
                if (!LayoutCatalog.Surfaces.ContainsKey(surface))
                    problems.Add(LayoutProblem.Error(file, "$.layouts." + surface,
                        $"\"{surface}\" isn't a surface a theme can lay out. The surfaces are {List(LayoutCatalog.Surfaces.Keys)}."));
            }
        }

        // ── Layouts ──────────────────────────────────────────────────────────

        /// <summary>Checks one layout file against the catalog, with the template names the theme has.</summary>
        public static List<LayoutProblem> ValidateLayout(LayoutFile layout, IReadOnlyCollection<string> templates)
        {
            var problems = new List<LayoutProblem>();
            if (!LayoutCatalog.Surfaces.TryGetValue(layout.Surface, out var surface))
            {
                problems.Add(LayoutProblem.Error(layout.File, "$.surface",
                    $"\"{layout.Surface}\" isn't a surface a theme can lay out. The surfaces are {List(LayoutCatalog.Surfaces.Keys)}."));
                return problems;
            }
            if (!layout.Variants.ContainsKey(LayoutFile.DefaultVariant))
                problems.Add(LayoutProblem.Error(layout.File, "$.variants",
                    "The layout has no \"default\" variant. Every layout needs one; \"tv\" is optional and used on a living-room PC."));

            foreach (var (name, root) in layout.Variants)
            {
                if (!LayoutCatalog.Variants.Contains(name, StringComparer.Ordinal))
                    problems.Add(LayoutProblem.Warning(layout.File, "$.variants." + name,
                        $"This Scarlett doesn't know the variant \"{name}\", so it is never used. The variants are {List(LayoutCatalog.Variants)}."));
                var context = new Context(layout.File, surface, templates, false, problems);
                CheckTree(root, context, LayoutLimits.MaxLayoutNodes, "variant");
                CheckFocus(root, context);
            }
            return problems;
        }

        // ── Templates ────────────────────────────────────────────────────────

        /// <summary>
        /// Checks a template: a tree of basic primitives within the template limits, bound to item fields, and visual
        /// states that change properties of its own nodes. A template is drawn on any surface, so its feeds and actions
        /// are checked against every surface's.
        /// </summary>
        public static List<LayoutProblem> ValidateTemplate(TemplateFile template, IReadOnlyCollection<string> templates)
        {
            var problems = new List<LayoutProblem>();
            if (template.Root == null) return problems;
            var context = new Context(template.File, null, templates, true, problems);
            CheckTree(template.Root, context, LayoutLimits.MaxTemplateNodes, "template");
            if (template.Root.FocusStart != null)
                problems.Add(LayoutProblem.Warning(template.File, template.Root.Path + ".focus",
                    "A template doesn't choose where the cursor starts; the layout that places it does. \"focus\" is ignored here."));

            var byId = template.Root.DescendantsAndSelf().Where(n => n.Id != null).GroupBy(n => n.Id!).ToDictionary(g => g.Key, g => g.First());
            foreach (var state in template.States.Values)
            {
                if (!LayoutCatalog.States.Contains(state.Name, StringComparer.Ordinal))
                    problems.Add(LayoutProblem.Warning(template.File, state.Path,
                        $"This Scarlett doesn't know the state \"{state.Name}\", so it never applies. The states are {List(LayoutCatalog.States)}."));
                if (state.Duration != null)
                    CheckValue(state.Duration, PropertyKind.Duration, null, state.Path + ".duration", context);
                foreach (var change in state.Changes)
                {
                    if (!byId.TryGetValue(change.Target, out var target))
                    {
                        problems.Add(LayoutProblem.Error(template.File, change.Path,
                            $"No node in this template has the id \"{change.Target}\". A state changes the template's own nodes, by their \"id\"."));
                        continue;
                    }
                    if (!LayoutCatalog.NodeTypes.TryGetValue(target.Type, out var spec)) continue;
                    if (!spec.Properties.TryGetValue(change.Property, out var property))
                    {
                        problems.Add(LayoutProblem.Warning(template.File, change.Path,
                            $"A \"{target.Type}\" has no property \"{change.Property}\", so the change is ignored.{Known(spec)}"));
                        continue;
                    }
                    CheckValue(change.Value, property.Kind, property.Words, change.Path, context);
                }
            }
            return problems;
        }

        // ── The tree ─────────────────────────────────────────────────────────

        /// <summary>What a tree is checked against, and where its problems go.</summary>
        private sealed record Context(string File, SurfaceSpec? Surface, IReadOnlyCollection<string> Templates, bool InTemplate, List<LayoutProblem> Problems)
        {
            public void Error(string path, string message) => Problems.Add(LayoutProblem.Error(File, path, message));

            public void Warning(string path, string message) => Problems.Add(LayoutProblem.Warning(File, path, message));
        }

        private static void CheckTree(LayoutNode root, Context context, int maxNodes, string what)
        {
            var ids = new Dictionary<string, LayoutNode>(StringComparer.Ordinal);
            int count = 0;
            bool tooDeep = false, tooMany = false;

            void Walk(LayoutNode node, int depth)
            {
                count++;
                if (count > maxNodes && !tooMany)
                {
                    tooMany = true;
                    context.Error(node.Path, $"A {what} may have at most {maxNodes} nodes; this one has more. Use fewer, or a template for repeated pieces.");
                }
                if (depth > LayoutLimits.MaxNodeDepth && !tooDeep)
                {
                    tooDeep = true;
                    context.Error(node.Path, $"Nodes may nest at most {LayoutLimits.MaxNodeDepth} deep; this one is {depth} deep. Flatten the tree.");
                }
                if (node.Id != null)
                {
                    if (ids.TryGetValue(node.Id, out var first))
                        context.Error(node.Path + ".id", $"The id \"{node.Id}\" is already used at {first.Path}. Each id must be unique in a {what}.");
                    else
                        ids[node.Id] = node;
                }
                CheckNode(node, context, depth == 1);
                foreach (var child in node.Children) Walk(child, depth + 1);
            }

            Walk(root, 1);
        }

        private static void CheckNode(LayoutNode node, Context context, bool isRoot)
        {
            if (!LayoutCatalog.NodeTypes.TryGetValue(node.Type, out var spec))
            {
                context.Error(node.Path + ".type", $"\"{node.Type}\" isn't a node type.{Suggest(node.Type, LayoutCatalog.NodeTypes.Keys)} The types are {List(LayoutCatalog.NodeTypes.Keys)}.");
                return;
            }
            if (context.InTemplate && spec.Kind != NodeKind.Basic)
                context.Error(node.Path + ".type",
                    $"A template is built from basic primitives, and \"{node.Type}\" isn't one. Use {List(LayoutCatalog.NodeTypes.Values.Where(t => t.Kind == NodeKind.Basic).Select(t => t.Type))}.");

            IReadOnlyDictionary<string, PropertySpec> properties = spec.Properties;
            if (spec.Kind == NodeKind.Part) properties = CheckPart(node, context);
            else if (node.Type == "template") CheckTemplateName(node, context);
            else if (node.Name != null)
                context.Warning(node.Path + ".name", $"\"name\" is for a part or a template; a \"{node.Type}\" ignores it.");

            if (node.Children.Count > 0 && !spec.HoldsChildren)
                context.Error(node.Path + ".children",
                    $"A \"{node.Type}\" can't hold children. Put them in a \"grid\", \"stack\" or \"layer\" beside it, or in a template it draws.");

            if (node.FocusStart != null && !isRoot)
                context.Warning(node.Path + ".focus", "Only a variant's root says where the cursor starts, so this \"focus\" is ignored.");

            if (node.When != null && context.Surface != null && !context.Surface.HasFeed(node.When.Feed))
                context.Error(node.When.Path + ".feed", $"\"{node.When.Feed}\" isn't a feed of {context.Surface.Id}.{FeedHint(node.When.Feed, context)}");

            CheckPlacement(node, context);
            if (spec.Availability != null && !context.InTemplate) CheckAvailability(node, spec, context);

            foreach (var (name, value) in node.Properties)
            {
                string path = node.Path + "." + name;
                if (!properties.TryGetValue(name, out var property))
                {
                    context.Warning(path, $"A \"{node.Type}\" has no property \"{name}\", so it is ignored.{Known(spec, properties)}");
                    continue;
                }
                CheckValue(value, property.Kind, property.Words, path, context);
            }
        }

        /// <summary>Checks a part's name against its surface and returns the parameters it takes.</summary>
        private static IReadOnlyDictionary<string, PropertySpec> CheckPart(LayoutNode node, Context context)
        {
            var none = new Dictionary<string, PropertySpec>();
            if (node.Name == null)
            {
                context.Error(node.Path + ".name", "A part needs a \"name\", such as \"home.hero.buttons\".");
                return none;
            }
            if (context.Surface == null) return none;
            if (context.Surface.Parts.TryGetValue(node.Name, out var part)) return part.Parameters;
            var owner = LayoutCatalog.SurfaceOfPart(node.Name);
            context.Error(node.Path + ".name", owner != null
                ? $"\"{node.Name}\" is a part of {owner.Id}, and a part only works on its own surface. Build this region from primitives instead."
                : $"\"{node.Name}\" isn't a part of {context.Surface.Id}.{Suggest(node.Name, context.Surface.Parts.Keys)} Its parts are {List(context.Surface.Parts.Keys)}.");
            return none;
        }

        private static void CheckTemplateName(LayoutNode node, Context context)
        {
            if (node.Name == null)
                context.Error(node.Path + ".name", "A \"template\" node needs the \"name\" of the template it places.");
            else if (!context.Templates.Contains(node.Name, StringComparer.Ordinal))
                context.Error(node.Path + ".name", $"There's no template named \"{node.Name}\".{Suggest(node.Name, context.Templates)} Define it in theme.json's \"templates\".");
        }

        /// <summary>
        /// Checks a node type that is only available on some surfaces for now (the carousel, which is Home's row) is
        /// used where it is, with the only values its properties can have there.
        /// </summary>
        private static void CheckAvailability(LayoutNode node, NodeTypeSpec spec, Context context)
        {
            if (context.Surface == null) return;
            if (!spec.Availability!.TryGetValue(context.Surface.Id, out var values))
            {
                context.Error(node.Path + ".type",
                    $"A \"{node.Type}\" isn't available on {context.Surface.Id} yet. For now it is only {List(spec.Availability.Keys)}'s own; using it anywhere comes later.");
                return;
            }
            foreach (var (name, value) in node.Properties)
            {
                if (!spec.Properties.ContainsKey(name)) continue;
                if (!values.TryGetValue(name, out var only))
                    context.Error(node.Path + "." + name,
                        $"A \"{node.Type}\" on {context.Surface.Id} can't take \"{name}\" yet. For now it is {context.Surface.Id}'s own and takes only {List(values.Keys)}.");
                else if (!value.IsString || value.Text != only)
                    context.Error(node.Path + "." + name,
                        $"A \"{node.Type}\" on {context.Surface.Id} is {context.Surface.Id}'s own for now, so its \"{name}\" can only be \"{only}\", not {value.Describe()}.");
            }
        }

        private static void CheckPlacement(LayoutNode node, Context context)
        {
            var placement = node.Placement;
            if (placement.Align != null && !LayoutCatalog.Alignments.Contains(placement.Align, StringComparer.Ordinal))
                context.Error(node.Path + ".align", $"\"{placement.Align}\" isn't an alignment. Use {List(LayoutCatalog.Alignments)}.");
            if (placement.AlignX != null && !LayoutCatalog.HorizontalAlignments.Contains(placement.AlignX, StringComparer.Ordinal))
                context.Error(node.Path + ".alignX", $"\"{placement.AlignX}\" isn't a horizontal alignment. Use {List(LayoutCatalog.HorizontalAlignments)}.");
            if (placement.AlignY != null && !LayoutCatalog.VerticalAlignments.Contains(placement.AlignY, StringComparer.Ordinal))
                context.Error(node.Path + ".alignY", $"\"{placement.AlignY}\" isn't a vertical alignment. Use {List(LayoutCatalog.VerticalAlignments)}.");
            if (placement.Align != null && (placement.AlignX != null || placement.AlignY != null))
                context.Error(node.Path + ".align",
                    "\"align\" sets both axes, so it can't be given with \"alignX\" or \"alignY\". Use \"align\" alone, or \"alignX\" and \"alignY\".");
            foreach (var (name, value) in placement.Sizes())
                CheckValue(value, name == LayoutNode.MarginKey ? PropertyKind.Thickness : PropertyKind.Number, null, node.Path + "." + name, context);
        }

        // ── Values ───────────────────────────────────────────────────────────

        private static void CheckValue(LayoutValue value, PropertyKind kind, IReadOnlyList<string>? words, string path, Context context)
        {
            switch (kind)
            {
                case PropertyKind.Feed:
                    if (!Text(value, path, context, "a feed ID")) return;
                    if (context.Surface != null ? !context.Surface.HasFeed(value.Text!) : !LayoutCatalog.Surfaces.Values.Any(s => s.HasFeed(value.Text!)))
                        context.Error(path, $"\"{value.Text}\" isn't a feed of {SurfaceName(context)}.{FeedHint(value.Text!, context)}");
                    return;
                case PropertyKind.Action:
                    if (!Text(value, path, context, "an action ID")) return;
                    if (context.Surface != null ? !context.Surface.HasAction(value.Text!) : !LayoutCatalog.Surfaces.Values.Any(s => s.HasAction(value.Text!)))
                        context.Error(path, $"\"{value.Text}\" isn't an action of {SurfaceName(context)}.{ActionHint(value.Text!, context)}");
                    return;
                case PropertyKind.Template:
                    if (!Text(value, path, context, "a template name")) return;
                    if (!context.Templates.Contains(value.Text!, StringComparer.Ordinal))
                        context.Error(path, $"There's no template named \"{value.Text}\".{Suggest(value.Text!, context.Templates)} Define it in theme.json's \"templates\".");
                    return;
                case PropertyKind.Number:
                    NumberOrToken(value, TokenKind.Measure, path, context);
                    return;
                case PropertyKind.TypeSize:
                    NumberOrToken(value, TokenKind.TypeSize, path, context);
                    return;
                case PropertyKind.Radius:
                    NumberOrToken(value, TokenKind.Radius, path, context);
                    return;
                case PropertyKind.Duration:
                    NumberOrToken(value, TokenKind.Duration, path, context);
                    return;
                case PropertyKind.Length:
                    if (value.IsString && (value.Text == "auto" || StarLength.IsMatch(value.Text!))) return;
                    NumberOrToken(value, TokenKind.Measure, path, context, "\"auto\", \"*\", \"2*\", ");
                    return;
                case PropertyKind.Lengths:
                    if (value.Kind != ValueKind.Array)
                    {
                        context.Error(path, $"This is a list of lengths, such as [\"*\", \"auto\"], not {value.Describe()}.");
                        return;
                    }
                    for (int i = 0; i < value.Items.Count; i++) CheckValue(value.Items[i], PropertyKind.Length, null, $"{path}[{i}]", context);
                    return;
                case PropertyKind.Thickness:
                    if (value.Kind != ValueKind.Array)
                    {
                        NumberOrToken(value, TokenKind.Measure, path, context);
                        return;
                    }
                    if (value.Items.Count is not (2 or 4))
                    {
                        context.Error(path, "A margin is one value, or a list of two (sides, then top and bottom) or four (left, top, right, bottom).");
                        return;
                    }
                    for (int i = 0; i < value.Items.Count; i++) NumberOrToken(value.Items[i], TokenKind.Measure, $"{path}[{i}]", context);
                    return;
                case PropertyKind.Color:
                    if (value.IsString && ColorLiteral.IsMatch(value.Text!)) return;
                    if (!Text(value, path, context, "a color (\"#RRGGBB\", \"#AARRGGBB\" or a color token)")) return;
                    Token(value.Text!, TokenKind.Color, path, context);
                    return;
                case PropertyKind.Word:
                    if (!Text(value, path, context, "one of " + List(words!))) return;
                    if (!words!.Contains(value.Text!, StringComparer.Ordinal))
                        context.Error(path, $"\"{value.Text}\" isn't one of {List(words!)}.");
                    return;
                case PropertyKind.Field:
                    if (!Text(value, path, context, "an item field")) return;
                    if (!LayoutCatalog.ItemFields.Contains(value.Text!, StringComparer.Ordinal))
                        context.Error(path, $"\"{value.Text}\" isn't an item field. The fields are {List(LayoutCatalog.ItemFields)}.");
                    return;
                case PropertyKind.Text:
                    Text(value, path, context, "text");
                    return;
            }
        }

        private static bool Text(LayoutValue value, string path, Context context, string what)
        {
            if (value.IsString) return true;
            context.Error(path, $"This must be {what}, not {value.Describe()}.");
            return false;
        }

        private static void NumberOrToken(LayoutValue value, TokenKind kind, string path, Context context, string alsoAllowed = "")
        {
            if (value.IsNumber)
            {
                if (value.Number < 0) context.Error(path, $"This can't be negative ({value.Describe()}).");
                return;
            }
            if (value.IsString)
            {
                Token(value.Text!, kind, path, context);
                return;
            }
            context.Error(path, $"This must be {alsoAllowed}a number or a {Describe(kind)} token, not {value.Describe()}.");
        }

        private static void Token(string name, TokenKind kind, string path, Context context)
        {
            if (LayoutCatalog.Tokens.TryGetValue(name, out var actual) && actual == kind) return;
            context.Error(path, $"\"{name}\" isn't a {Describe(kind)} token.{Hint(name, kind)}");
        }

        // ── Focus and reachability ───────────────────────────────────────────

        /// <summary>
        /// Checks the named moves and <c>focus.start</c> point at regions, then walks the moves from the start and checks
        /// that every Required action is on a region the cursor reaches.
        /// </summary>
        private static void CheckFocus(LayoutNode root, Context context)
        {
            var nodes = root.DescendantsAndSelf().ToList();
            var byId = new Dictionary<string, LayoutNode>(StringComparer.Ordinal);
            foreach (var node in nodes)
                if (node.Id != null && !byId.ContainsKey(node.Id)) byId[node.Id] = node;

            bool anyMoves = false;
            foreach (var node in nodes)
                foreach (var direction in LayoutNode.Directions)
                {
                    if (!node.Moves.TryGetValue(direction, out var targets)) continue;
                    anyMoves = true;
                    for (int i = 0; i < targets.Count; i++)
                    {
                        string path = targets.Count == 1 ? $"{node.Path}.{direction}" : $"{node.Path}.{direction}[{i}]";
                        CheckRegion(targets[i], byId, path, context, $"The move {direction}");
                    }
                }

            LayoutNode? start = null;
            if (root.FocusStart != null) start = CheckRegion(root.FocusStart, byId, root.Path + ".focus.start", context, "focus.start");

            var surface = context.Surface!;
            var regions = nodes.Where(n => TakesCursor(n, surface)).ToList();
            var parts = new HashSet<string>(nodes.Where(n => n.Type == "part" && n.Name != null).Select(n => n.Name!), StringComparer.Ordinal);
            var required = surface.Actions.Where(a => a.Required && (a.RequiredWith == null || a.RequiredWith.Any(parts.Contains))).ToList();
            // Nothing more to say when nothing is required, or when focus.start is already reported as wrong.
            if (required.Count == 0 || (root.FocusStart != null && start == null)) return;

            if (start == null || (!anyMoves && regions.Count > 1))
            {
                // The spatial check, which lays the screen out, decides these; nothing can be said from the file alone.
                context.Warning(root.Path, start == null
                    ? "The variant doesn't say where the cursor starts (\"focus\": { \"start\": id }), so whether its Required actions can be reached is left to the on-screen check."
                    : "The variant names no moves, so whether its Required actions can be reached is left to the on-screen check. Name \"up\", \"down\", \"left\" and \"right\" to check it here.");
                return;
            }

            var reached = new HashSet<LayoutNode>(ReferenceEqualityComparer.Instance);
            var queue = new Queue<LayoutNode>();
            reached.Add(start);
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                var node = queue.Dequeue();
                foreach (var targets in node.Moves.Values)
                    foreach (var id in targets)
                        if (byId.TryGetValue(id, out var next) && TakesCursor(next, surface) && reached.Add(next)) queue.Enqueue(next);
            }

            var carried = new HashSet<string>(reached.SelectMany(n => Carries(n, surface)), StringComparer.Ordinal);
            foreach (var action in required)
            {
                if (carried.Contains(action.Id)) continue;
                string why = action.RequiredWith != null ? $" (it is Required while {string.Join(" or ", action.RequiredWith)} is in the layout)" : "";
                context.Error(root.Path,
                    $"The Required action \"{action.Id}\"{why} isn't on any region the cursor can reach from \"{start.Id}\". Bind it on a region the moves lead to.");
            }
        }

        private static LayoutNode? CheckRegion(string id, Dictionary<string, LayoutNode> byId, string path, Context context, string what)
        {
            if (!byId.TryGetValue(id, out var target))
            {
                context.Error(path, $"{what} names \"{id}\", but no node in this variant has that id.{Suggest(id, byId.Keys)}");
                return null;
            }
            if (!TakesCursor(target, context.Surface!))
            {
                context.Error(path, $"{what} names \"{id}\", a \"{target.Type}\"{(target.Name != null ? $" ({target.Name})" : "")} that doesn't take the cursor. Name a region: a button, a smart primitive like a carousel, or a part that takes the cursor.");
                return null;
            }
            return target;
        }

        /// <summary>Whether a node is a region the cursor can be on.</summary>
        internal static bool TakesCursor(LayoutNode node, SurfaceSpec surface)
        {
            if (!LayoutCatalog.NodeTypes.TryGetValue(node.Type, out var spec)) return false;
            if (spec.Kind == NodeKind.Part)
                return node.Name != null && surface.Parts.TryGetValue(node.Name, out var part) && part.TakesCursor;
            return spec.TakesCursor;
        }

        /// <summary>The actions a region runs: those its properties bind, and a part's own.</summary>
        internal static IEnumerable<string> Carries(LayoutNode node, SurfaceSpec surface)
        {
            if (!LayoutCatalog.NodeTypes.TryGetValue(node.Type, out var spec)) yield break;
            if (spec.Kind == NodeKind.Part)
            {
                if (node.Name != null && surface.Parts.TryGetValue(node.Name, out var part))
                    foreach (var action in part.Carries) yield return action;
                yield break;
            }
            foreach (var (name, value) in node.Properties)
                if (spec.Properties.TryGetValue(name, out var property) && property.Kind == PropertyKind.Action && value.IsString)
                    yield return value.Text!;
        }

        // ── Messages ─────────────────────────────────────────────────────────

        private static string SurfaceName(Context context) => context.Surface?.Id ?? "any surface";

        private static string FeedHint(string id, Context context) =>
            context.Surface != null ? Suggest(id, context.Surface.Feeds) : "";

        private static string ActionHint(string id, Context context) =>
            context.Surface != null ? Suggest(id, context.Surface.Actions.Select(a => a.Id)) : "";

        private static string Describe(TokenKind kind) => kind switch
        {
            TokenKind.Color => "color",
            TokenKind.TypeSize => "type size",
            TokenKind.Radius => "radius",
            TokenKind.Duration => "duration",
            _ => "measure",
        };

        /// <summary>A hint when a token name is one of another kind, or close to one of this kind.</summary>
        private static string Hint(string name, TokenKind kind)
        {
            if (LayoutCatalog.Tokens.TryGetValue(name, out var other) && other != kind) return $" It is a {Describe(other)} token.";
            return Suggest(name, LayoutCatalog.Tokens.Where(t => t.Value == kind).Select(t => t.Key));
        }

        private static string Known(NodeTypeSpec spec, IReadOnlyDictionary<string, PropertySpec>? properties = null)
        {
            var names = (properties ?? spec.Properties).Keys.ToList();
            return names.Count == 0 ? $" A \"{spec.Type}\" takes only the fields every node has." : $" It knows {List(names)}.";
        }

        /// <summary>" Did you mean …?" for the closest name, when one is close.</summary>
        private static string Suggest(string name, IEnumerable<string> candidates)
        {
            string? best = null;
            int bestDistance = int.MaxValue;
            foreach (var candidate in candidates)
            {
                int d = Distance(name.ToLowerInvariant(), candidate.ToLowerInvariant());
                if (d < bestDistance) (best, bestDistance) = (candidate, d);
            }
            return best != null && bestDistance <= Math.Max(2, name.Length / 4) ? $" Did you mean \"{best}\"?" : "";
        }

        private static int Distance(string a, string b)
        {
            var row = new int[b.Length + 1];
            for (int j = 0; j <= b.Length; j++) row[j] = j;
            for (int i = 1; i <= a.Length; i++)
            {
                int diagonal = row[0];
                row[0] = i;
                for (int j = 1; j <= b.Length; j++)
                {
                    int above = row[j];
                    row[j] = Math.Min(Math.Min(row[j] + 1, row[j - 1] + 1), diagonal + (a[i - 1] == b[j - 1] ? 0 : 1));
                    diagonal = above;
                }
            }
            return row[b.Length];
        }

        private static string List(IEnumerable<string> names) =>
            string.Join(", ", names.Select(n => "\"" + n + "\""));
    }
}
