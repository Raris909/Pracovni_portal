import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:pracovni_portal_mobileapp/core/storage/settings_storage.dart';
import 'package:pracovni_portal_mobileapp/core/theme/app_theme.dart';
import 'package:pracovni_portal_mobileapp/core/theme/status_colors.dart';
import 'package:pracovni_portal_mobileapp/core/theme/theme_mode_controller.dart';

class _MemorySettings extends SettingsStorage {
  ThemeMode? stored;

  @override
  Future<ThemeMode?> readThemeMode() async => stored;

  @override
  Future<void> writeThemeMode(ThemeMode mode) async => stored = mode;
}

ProviderContainer _container(_MemorySettings storage) {
  final container = ProviderContainer(overrides: [
    settingsStorageProvider.overrideWithValue(storage),
  ]);
  addTearDown(container.dispose);
  return container;
}

void main() {
  test('theme mode defaults to system and persists changes', () async {
    final storage = _MemorySettings();
    final container = _container(storage);

    expect(container.read(themeModeProvider), ThemeMode.system);

    await container.read(themeModeProvider.notifier).setMode(ThemeMode.dark);

    expect(container.read(themeModeProvider), ThemeMode.dark);
    expect(storage.stored, ThemeMode.dark);
  });

  test('saved theme mode is restored on start', () async {
    final storage = _MemorySettings()..stored = ThemeMode.light;
    final container = _container(storage);

    container.read(themeModeProvider);
    await Future<void>.delayed(Duration.zero);

    expect(container.read(themeModeProvider), ThemeMode.light);
  });

  test('light and dark themes differ and carry status colors', () {
    final light = AppTheme.light();
    final dark = AppTheme.dark();

    expect(light.brightness, Brightness.light);
    expect(dark.brightness, Brightness.dark);
    expect(light.extension<StatusColors>()!.success, StatusColors.light.success);
    expect(dark.extension<StatusColors>()!.success, StatusColors.dark.success);
    expect(light.colorScheme.surface, isNot(dark.colorScheme.surface));
  });
}
