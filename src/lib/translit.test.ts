import { test } from 'vitest';
import assert from 'node:assert/strict';
import { latinToCyrillicUz as t } from './translit';

test('lotin → kirill transliteratsiya', () => {
  assert.equal(t("O'zbekiston"), 'Ўзбекистон');
  assert.equal(t('Mijozlar'), 'Мижозлар');
  assert.equal(t('Savdo varonkasi'), 'Савдо варонкаси');
  assert.equal(t("Yo'qotildi"), 'Йўқотилди');
  assert.equal(t('Hujjatlar'), 'Ҳужжатлар');
  assert.equal(t('Sozlamalar'), 'Созламалар');
  assert.equal(t('Chiqish'), 'Чиқиш');
  assert.equal(t('Ehtiyojni aniqlash'), 'Эҳтиёжни аниқлаш');
  assert.equal(t("Bog'langan mijoz"), 'Боғланган мижоз');
  assert.equal(t('CRM va AI'), 'CRM ва AI');
  assert.equal(t('{count} ta bitim'), '{count} та битим');
  assert.equal(t("a'zo"), 'аъзо');
  assert.equal(t('Yangi'), 'Янги');
  assert.equal(t('Sana: 2026-11-17'), 'Сана: 2026-11-17');
});
