import 'package:intl/intl.dart';

final _date = DateFormat('d. M. y', 'cs');
final _dateTime = DateFormat('EEEE d. M. y, HH:mm', 'cs');
final _time = DateFormat('HH:mm', 'cs');

String formatDate(DateTime value) => _date.format(value.toLocal());

String formatDateTime(DateTime value) => _dateTime.format(value.toLocal());

String formatTime(DateTime value) => _time.format(value.toLocal());

/// Chat list style: time for today, date otherwise.
String formatRelative(DateTime value) {
  final local = value.toLocal();
  final now = DateTime.now();
  final sameDay =
      local.year == now.year && local.month == now.month && local.day == now.day;
  return sameDay ? formatTime(local) : formatDate(local);
}

String formatFileSize(int bytes) {
  if (bytes < 1024) return '$bytes B';
  if (bytes < 1024 * 1024) return '${(bytes / 1024).toStringAsFixed(0)} KB';
  return '${(bytes / (1024 * 1024)).toStringAsFixed(1)} MB';
}

/// `yyyy-MM-dd`, the format of the backend's `DateOnly`.
String toApiDate(DateTime value) =>
    '${value.year.toString().padLeft(4, '0')}-${value.month.toString().padLeft(2, '0')}-${value.day.toString().padLeft(2, '0')}';

/// Date range such as `3/2022 – současnost`.
String formatRange(DateTime start, DateTime? end) =>
    '${start.month}/${start.year} – ${end == null ? 'současnost' : '${end.month}/${end.year}'}';
