// @ts-check
// Quy ước lint của cổng web (docs/web/CONVENTIONS.md §3, SECURITY.md SEC-33).
const eslint = require('@eslint/js');
const { defineConfig } = require('eslint/config');
const tseslint = require('typescript-eslint');
const angular = require('angular-eslint');

module.exports = defineConfig([
  {
    // Client sinh tự động từ OpenAPI – không sửa tay, không lint
    ignores: ['src/app/api/**'],
  },
  {
    files: ['**/*.ts'],
    extends: [
      eslint.configs.recommended,
      tseslint.configs.recommended,
      tseslint.configs.stylistic,
      angular.configs.tsRecommended,
    ],
    processor: angular.processInlineTemplates,
    rules: {
      '@angular-eslint/directive-selector': ['error', { type: 'attribute', prefix: 'sps', style: 'camelCase' }],
      '@angular-eslint/component-selector': ['error', { type: 'element', prefix: 'sps', style: 'kebab-case' }],
      '@angular-eslint/prefer-on-push-component-change-detection': 'error',
      '@typescript-eslint/no-explicit-any': 'error',
      'no-console': ['error', { allow: ['error'] }],
      // Không bao giờ tắt cơ chế chống XSS của Angular
      'no-restricted-syntax': [
        'error',
        {
          selector: "CallExpression[callee.property.name=/^bypassSecurityTrust/]",
          message: 'bypassSecurityTrust* is forbidden (SECURITY.md SEC-33).',
        },
        {
          selector: "MemberExpression[property.name='innerHTML']",
          message: 'Direct innerHTML access is forbidden (SECURITY.md SEC-33).',
        },
      ],
      'no-restricted-globals': [
        'error',
        { name: 'localStorage', message: 'Do not store session data in localStorage (SECURITY.md SEC-02).' },
        { name: 'sessionStorage', message: 'Do not store session data in sessionStorage (SECURITY.md SEC-02).' },
      ],
    },
  },
  {
    files: ['**/*.html'],
    extends: [angular.configs.templateRecommended, angular.configs.templateAccessibility],
    rules: {
      '@angular-eslint/template/no-inline-styles': 'off',
    },
  },
]);
