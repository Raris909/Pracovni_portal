import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../storage/settings_storage.dart';

/// Light / dark / follow-the-system, restored from storage on start.
class ThemeModeController extends Notifier<ThemeMode> {
  @override
  ThemeMode build() {
    Future.microtask(_load);
    return ThemeMode.system;
  }

  Future<void> _load() async {
    final saved = await ref.read(settingsStorageProvider).readThemeMode();
    if (saved != null) state = saved;
  }

  Future<void> setMode(ThemeMode mode) async {
    state = mode;
    await ref.read(settingsStorageProvider).writeThemeMode(mode);
  }
}

final themeModeProvider = NotifierProvider<ThemeModeController, ThemeMode>(ThemeModeController.new);
