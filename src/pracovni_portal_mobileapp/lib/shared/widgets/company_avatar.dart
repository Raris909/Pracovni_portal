import 'package:flutter/material.dart';

/// Rounded-square avatar with the company's initial. The hue is derived from the name,
/// so every company keeps its own color; lightness adapts to light/dark mode.
class CompanyAvatar extends StatelessWidget {
  const CompanyAvatar({super.key, required this.name, this.size = 46});

  final String name;
  final double size;

  @override
  Widget build(BuildContext context) {
    final isDark = Theme.of(context).brightness == Brightness.dark;
    final hue = (name.codeUnits.fold<int>(0, (sum, c) => (sum * 31 + c) % 360)).toDouble();
    final background = HSLColor.fromAHSL(1, hue, 0.45, isDark ? 0.30 : 0.88).toColor();
    final foreground = HSLColor.fromAHSL(1, hue, 0.60, isDark ? 0.85 : 0.30).toColor();
    return Container(
      width: size,
      height: size,
      alignment: Alignment.center,
      decoration: BoxDecoration(color: background, borderRadius: BorderRadius.circular(size * 0.3)),
      child: Text(
        name.isEmpty ? '?' : name[0].toUpperCase(),
        style: TextStyle(
          color: foreground,
          fontSize: size * 0.42,
          fontWeight: FontWeight.w800,
        ),
      ),
    );
  }
}
