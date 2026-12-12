import 'package:flutter/material.dart';

/// Semantic colors that Material's color scheme does not provide (success, warning).
/// Tuned separately for light and dark mode so they keep enough contrast on both.
@immutable
class StatusColors extends ThemeExtension<StatusColors> {
  const StatusColors({required this.success, required this.warning});

  final Color success;
  final Color warning;

  static const light = StatusColors(success: Color(0xFF1B8A4B), warning: Color(0xFFB7791F));
  static const dark = StatusColors(success: Color(0xFF5AD08B), warning: Color(0xFFF0B54A));

  @override
  StatusColors copyWith({Color? success, Color? warning}) =>
      StatusColors(success: success ?? this.success, warning: warning ?? this.warning);

  @override
  StatusColors lerp(ThemeExtension<StatusColors>? other, double t) {
    if (other is! StatusColors) return this;
    return StatusColors(
      success: Color.lerp(success, other.success, t)!,
      warning: Color.lerp(warning, other.warning, t)!,
    );
  }
}

extension StatusColorsContext on BuildContext {
  StatusColors get statusColors => Theme.of(this).extension<StatusColors>() ?? StatusColors.light;
}
