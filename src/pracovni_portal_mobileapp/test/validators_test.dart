import 'package:flutter_test/flutter_test.dart';
import 'package:pracovni_portal_mobileapp/core/utils/formatters.dart';
import 'package:pracovni_portal_mobileapp/core/utils/validators.dart';

void main() {
  group('Validators.email', () {
    test('accepts valid and rejects invalid addresses', () {
      expect(Validators.email('jan@domena.cz'), isNull);
      expect(Validators.email(''), isNotNull);
      expect(Validators.email('jan@domena'), isNotNull);
      expect(Validators.email('jan domena@x.cz'), isNotNull);
    });
  });

  group('Validators.newPassword (mirrors RegisterRequest)', () {
    test('accepts a strong password', () {
      expect(Validators.newPassword('Silne-Heslo-2026'), isNull);
    });

    test('rejects each missing requirement', () {
      expect(Validators.newPassword('Kratke1!'), contains('12 až 128'));
      expect(Validators.newPassword('bezvelkych-1234!'), contains('velké'));
      expect(Validators.newPassword('BEZMALYCH-1234!'), contains('malé'));
      expect(Validators.newPassword('BezCislice-Heslo!'), contains('číslici'));
      expect(Validators.newPassword('BezSpecialnihoZnaku1'), contains('speciální'));
    });
  });

  group('Other validators', () {
    test('country code is two upper case letters', () {
      expect(Validators.countryCode(''), isNull);
      expect(Validators.countryCode('CZ'), isNull);
      expect(Validators.countryCode('cz'), isNotNull);
      expect(Validators.countryCode('CZE'), isNotNull);
    });

    test('required honours max length', () {
      expect(Validators.required('  ', label: 'Jméno'), 'Jméno je povinné.');
      expect(Validators.required('a' * 101, maxLength: 100), isNotNull);
      expect(Validators.required('Jan', maxLength: 100), isNull);
    });
  });

  group('Formatters', () {
    test('toApiDate matches DateOnly format', () {
      expect(toApiDate(DateTime(2024, 3, 7)), '2024-03-07');
    });

    test('formatFileSize', () {
      expect(formatFileSize(512), '512 B');
      expect(formatFileSize(2048), '2 KB');
      expect(formatFileSize(3 * 1024 * 1024), '3.0 MB');
    });
  });
}
