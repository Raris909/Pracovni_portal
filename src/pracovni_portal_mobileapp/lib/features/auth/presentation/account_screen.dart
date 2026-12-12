import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../core/network/api_client.dart';
import '../../../core/theme/theme_mode_controller.dart';
import '../../../core/utils/validators.dart';
import '../../../shared/widgets/state_views.dart';
import '../data/account_repository.dart';
import 'auth_controller.dart';

class AccountScreen extends ConsumerStatefulWidget {
  const AccountScreen({super.key});

  @override
  ConsumerState<AccountScreen> createState() => _AccountScreenState();
}

class _AccountScreenState extends ConsumerState<AccountScreen> {
  final _formKey = GlobalKey<FormState>();
  final _current = TextEditingController();
  final _new = TextEditingController();
  final _confirm = TextEditingController();
  bool _busy = false;
  bool _obscure = true;
  String? _error;

  @override
  void dispose() {
    _current.dispose();
    _new.dispose();
    _confirm.dispose();
    super.dispose();
  }

  Future<void> _changePassword() async {
    if (!_formKey.currentState!.validate()) return;
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      await ref
          .read(accountRepositoryProvider)
          .changePassword(currentPassword: _current.text, newPassword: _new.text);
      _current.clear();
      _new.clear();
      _confirm.clear();
      if (mounted) showSnack(context, 'Heslo bylo změněno.');
    } catch (e) {
      if (mounted) setState(() => _error = errorText(e));
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _deactivate() async {
    final password = TextEditingController();
    final confirmed = await showDialog<bool>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: const Text('Deaktivovat účet?'),
        content: Column(
          mainAxisSize: MainAxisSize.min,
          children: [
            const Text('Po deaktivaci se již nebudete moci přihlásit. Pro potvrzení zadejte heslo.'),
            const SizedBox(height: 12),
            TextField(
              controller: password,
              obscureText: true,
              decoration: const InputDecoration(labelText: 'Současné heslo'),
            ),
          ],
        ),
        actions: [
          TextButton(onPressed: () => Navigator.pop(ctx, false), child: const Text('Zrušit')),
          FilledButton(
            style: FilledButton.styleFrom(backgroundColor: Theme.of(ctx).colorScheme.error),
            onPressed: () => Navigator.pop(ctx, true),
            child: const Text('Deaktivovat'),
          ),
        ],
      ),
    );
    final value = password.text;
    password.dispose();
    if (confirmed != true) return;
    if (value.isEmpty) {
      if (mounted) showSnack(context, 'Heslo je povinné.', error: true);
      return;
    }
    try {
      await ref.read(accountRepositoryProvider).deactivate(currentPassword: value);
      await ref.read(authControllerProvider.notifier).logout();
    } catch (e) {
      if (mounted) showSnack(context, errorText(e), error: true);
    }
  }

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final user = ref.watch(authControllerProvider).user;
    return Scaffold(
      appBar: AppBar(title: const Text('Účet')),
      body: ListView(
        padding: const EdgeInsets.all(16),
        children: [
          if (user != null)
            ListTile(
              contentPadding: EdgeInsets.zero,
              leading: CircleAvatar(child: Text(user.initials)),
              title: Text(user.fullName),
              subtitle: Text(user.email),
            ),
          const SectionHeader('Vzhled'),
          SegmentedButton<ThemeMode>(
            showSelectedIcon: false,
            segments: const [
              ButtonSegment(
                  value: ThemeMode.system, icon: Icon(Icons.brightness_auto), label: Text('Systém')),
              ButtonSegment(
                  value: ThemeMode.light, icon: Icon(Icons.light_mode_outlined), label: Text('Světlý')),
              ButtonSegment(
                  value: ThemeMode.dark, icon: Icon(Icons.dark_mode_outlined), label: Text('Tmavý')),
            ],
            selected: {ref.watch(themeModeProvider)},
            onSelectionChanged: (selection) =>
                ref.read(themeModeProvider.notifier).setMode(selection.first),
          ),
          const SectionHeader('Změna hesla'),
          Form(
            key: _formKey,
            child: Column(
              children: [
                TextFormField(
                  controller: _current,
                  obscureText: _obscure,
                  decoration: const InputDecoration(labelText: 'Současné heslo'),
                  validator: (v) => (v == null || v.isEmpty) ? 'Současné heslo je povinné.' : null,
                ),
                const SizedBox(height: 12),
                TextFormField(
                  controller: _new,
                  obscureText: _obscure,
                  decoration: InputDecoration(
                    labelText: 'Nové heslo',
                    helperText: 'Min. 12 znaků, velké i malé písmeno, číslice a speciální znak.',
                    helperMaxLines: 2,
                    suffixIcon: IconButton(
                      icon: Icon(_obscure ? Icons.visibility : Icons.visibility_off),
                      onPressed: () => setState(() => _obscure = !_obscure),
                    ),
                  ),
                  validator: (v) {
                    final base = Validators.newPassword(v);
                    if (base != null) return base;
                    if (v == _current.text) return 'Nové heslo se musí lišit od současného.';
                    return null;
                  },
                ),
                const SizedBox(height: 12),
                TextFormField(
                  controller: _confirm,
                  obscureText: _obscure,
                  decoration: const InputDecoration(labelText: 'Potvrzení nového hesla'),
                  validator: (v) => v != _new.text ? 'Zadaná hesla se neshodují.' : null,
                ),
                if (_error != null) ...[
                  const SizedBox(height: 12),
                  Text(_error!, style: TextStyle(color: theme.colorScheme.error)),
                ],
                const SizedBox(height: 16),
                SizedBox(
                  width: double.infinity,
                  child: FilledButton(
                    onPressed: _busy ? null : _changePassword,
                    child: _busy
                        ? const SizedBox(
                            height: 20, width: 20, child: CircularProgressIndicator(strokeWidth: 2))
                        : const Text('Změnit heslo'),
                  ),
                ),
              ],
            ),
          ),
          const SectionHeader('Nebezpečná zóna'),
          OutlinedButton.icon(
            style: OutlinedButton.styleFrom(foregroundColor: theme.colorScheme.error),
            icon: const Icon(Icons.person_off_outlined),
            label: const Text('Deaktivovat účet'),
            onPressed: _deactivate,
          ),
          const SizedBox(height: 24),
        ],
      ),
    );
  }
}
