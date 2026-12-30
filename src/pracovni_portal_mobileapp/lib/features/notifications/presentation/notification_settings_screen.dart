import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../core/network/api_client.dart';

class NotificationSettingsScreen extends ConsumerStatefulWidget {
  const NotificationSettingsScreen({super.key});

  @override
  ConsumerState<NotificationSettingsScreen> createState() =>
      _NotificationSettingsScreenState();
}

class _NotificationSettingsScreenState
    extends ConsumerState<NotificationSettingsScreen> {
  static const _path = '/api/notifications/preferences';
  static const _labels = {
    'chat': 'Zprávy v chatu',
    'applications': 'Přihlášky a výběrová řízení',
    'interviews': 'Nové termíny pohovorů',
    'reminder24Hours': 'První připomínka',
    'reminder1Hour': 'Druhá připomínka',
  };
  final _first = _LeadTime();
  final _second = _LeadTime();
  Map<String, bool>? _values;
  bool _saving = false;
  String? _error;

  @override
  void dispose() {
    _first.dispose();
    _second.dispose();
    super.dispose();
  }

  String? _timingError(Map<String, bool> values) {
    final first = values['reminder24Hours']!;
    final second = values['reminder1Hour']!;
    if ((first && _first.total == null) || (second && _second.total == null)) {
      return 'Zadejte 0 až 59 minut a celkový předstih od 1 minuty do 7 dnů.';
    }
    if (first && second && _first.total == _second.total) {
      return 'Zvolte dva různé časy nebo jednu připomínku vypněte.';
    }
    return null;
  }

  @override
  void initState() {
    super.initState();
    _load();
  }

  Future<void> _load() async {
    setState(() => _error = null);
    try {
      final result = await apiCall(
        () => ref.read(dioProvider).get<Map<String, dynamic>>(_path),
      );
      if (!mounted) return;
      final data = result.data!;
      _first.setMinutes(data['firstReminderMinutes'] as int? ?? 1440);
      _second.setMinutes(data['secondReminderMinutes'] as int? ?? 60);
      setState(() => _values = {
            for (final key in [..._labels.keys, 'team']) key: data[key] as bool,
          });
    } on ApiException catch (e) {
      if (mounted) setState(() => _error = e.message);
    }
  }

  Future<void> _save() async {
    setState(() {
      _saving = true;
      _error = null;
    });
    try {
      await apiCall(() => ref.read(dioProvider).put<void>(_path, data: {
            ..._values!,
            'firstReminderMinutes': _first.total ?? _first.initial,
            'secondReminderMinutes': _second.total ?? _second.initial,
          }));
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(content: Text('Nastavení oznámení je uložené.')),
      );
      Navigator.of(context).pop();
    } on ApiException catch (e) {
      if (mounted) setState(() => _error = e.message);
    } finally {
      if (mounted) setState(() => _saving = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final values = _values;
    final timingError = values == null ? null : _timingError(values);
    return Scaffold(
      appBar: AppBar(title: const Text('Nastavení oznámení')),
      body: SafeArea(
        child: ListView(
          padding: const EdgeInsets.all(16),
          children: [
            if (_error != null) Text(_error!),
            if (values == null && _error == null)
              const LinearProgressIndicator()
            else if (values == null)
              TextButton(onPressed: _load, child: const Text('Zkusit znovu'))
            else ...[
              const Text(
                'Změny platí pro nová oznámení na všech zařízeních. '
                'Dosavadní oznámení zůstanou ve schránce.',
              ),
              for (final option in _labels.entries) ...[
                if (option.key == 'reminder24Hours')
                  const Padding(
                    padding: EdgeInsets.only(top: 16),
                    child: Text('Připomínky pohovoru od 1 minuty do 7 dnů před začátkem'),
                  ),
                SwitchListTile(
                  contentPadding: EdgeInsets.zero,
                  title: Text(option.value),
                  value: values[option.key]!,
                  onChanged: _saving
                      ? null
                      : (value) => setState(() => values[option.key] = value),
                ),
                if (values[option.key]! && option.key == 'reminder24Hours')
                  _fields(_first),
                if (values[option.key]! && option.key == 'reminder1Hour')
                  _fields(_second),
              ],
              if (timingError != null)
                Text(timingError, style: TextStyle(color: Theme.of(context).colorScheme.error)),
              FilledButton(
                onPressed: _saving || timingError != null ? null : _save,
                child: Text(_saving ? 'Ukládám…' : 'Uložit nastavení'),
              ),
              TextButton(
                onPressed: _saving
                    ? null
                    : () => setState(() {
                          _first.setMinutes(1440);
                          _second.setMinutes(60);
                          for (final key in _labels.keys) {
                            values[key] = true;
                          }
                        }),
                child: const Text('Obnovit výchozí'),
              ),
            ],
          ],
        ),
      ),
    );
  }

  Widget _fields(_LeadTime time) {
    Widget field(String label, TextEditingController controller) => Expanded(
          child: TextField(
            controller: controller,
            enabled: !_saving,
            decoration: InputDecoration(labelText: label),
            keyboardType: TextInputType.number,
            inputFormatters: [FilteringTextInputFormatter.digitsOnly],
            onChanged: (_) => setState(() {}),
          ),
        );
    return Padding(
      padding: const EdgeInsets.only(bottom: 16),
      child: Row(children: [
        field('Hodiny', time.hours),
        const SizedBox(width: 16),
        field('Minuty', time.minutes),
      ]),
    );
  }
}

class _LeadTime {
  final hours = TextEditingController();
  final minutes = TextEditingController();
  late int initial;

  void setMinutes(int value) {
    initial = value;
    hours.text = (value ~/ 60).toString();
    minutes.text = (value % 60).toString();
  }

  int? get total {
    final h = int.tryParse(hours.text);
    final m = int.tryParse(minutes.text);
    if (h == null || m == null || h < 0 || h > 168 || m < 0 || m > 59) {
      return null;
    }
    final result = h * 60 + m;
    return result >= 1 && result <= 10080 ? result : null;
  }

  void dispose() {
    hours.dispose();
    minutes.dispose();
  }
}
