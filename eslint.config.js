import tseslint from 'typescript-eslint';
import reactHooks from 'eslint-plugin-react-hooks';

// Minimal qoidalar: hook qoidalari (haqiqiy xatolarni ushlaydi). Uslub qoidalari ataylab qo'shilmagan.
export default tseslint.config(
  { ignores: ['dist', 'node_modules', 'backend', 'test-results', 'playwright-report', 'deploy'] },
  {
    files: ['src/**/*.{ts,tsx}', 'e2e/**/*.ts'],
    languageOptions: { parser: tseslint.parser },
    plugins: { 'react-hooks': reactHooks },
    rules: {
      'react-hooks/rules-of-hooks': 'error',
      'react-hooks/exhaustive-deps': 'warn',
    },
  },
);
