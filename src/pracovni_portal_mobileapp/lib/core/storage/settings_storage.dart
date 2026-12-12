import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';

/// Non-sensitive user preferences (currently the theme mode), kept across restarts and logouts.
class SettingsStorage {
  SettingsStorage([FlutterSecureStorage? storage])
      : _storage = storage ?? const FlutterSecureStorage();

  static const _themeKey = 'theme_mode';
  final FlutterSecureStorage _storage;

  Future<ThemeMode?> readThemeMode() async {
    try {
      final raw = await _storage.read(key: _themeKey);
      for (final mode in ThemeMode.values) {
        if (mode.name == raw) return mode;
      }
    } catch (_) {}
    return null;
  }

  Future<void> writeThemeMode(ThemeMode mode) async {
    try {
      await _storage.write(key: _themeKey, value: mode.name);
    } catch (_) {}
  }
}

final settingsStorageProvider = Provider<SettingsStorage>((ref) => SettingsStorage());
