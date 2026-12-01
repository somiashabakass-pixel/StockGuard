import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, signal } from '@angular/core';
import {
  FormBuilder,
  ReactiveFormsModule,
  Validators,
} from '@angular/forms';
import { Router } from '@angular/router';
import { MatButtonModule } from '@angular/material/button';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';

import { AuthService } from '../../../core/auth/auth.service';

@Component({
  selector: 'app-login',
  standalone: true,
  imports: [
    ReactiveFormsModule,
    MatButtonModule,
    MatCheckboxModule,
    MatFormFieldModule,
    MatInputModule,
  ],
  templateUrl: './login.html',
  styleUrl: './login.scss',
})
export class Login {
  private readonly formBuilder = inject(FormBuilder);
  private readonly router = inject(Router);

  readonly auth = inject(AuthService);
  readonly errorMessage = signal('');
  readonly passwordVisible = signal(false);

  readonly form = this.formBuilder.nonNullable.group({
    email: [
      '',
      [
        Validators.required,
        Validators.email,
        Validators.maxLength(256),
      ],
    ],
    password: [
      '',
      [
        Validators.required,
        Validators.maxLength(128),
      ],
    ],
    rememberMe: [false],
  });

  togglePassword(): void {
    this.passwordVisible.update(value => !value);
  }

  async submit(): Promise<void> {
    if (this.auth.busy()) {
      return;
    }

    this.errorMessage.set('');

    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    try {
      await this.auth.login(this.form.getRawValue());

      await this.router.navigateByUrl('/overview');
    } catch (error) {
      if (error instanceof HttpErrorResponse) {
        switch (error.status) {
          case 400:
            this.errorMessage.set(
              'Please check your email and password.',
            );
            break;
          case 401:
            this.errorMessage.set(
              'Unable to sign in. Check your credentials and account status.',
            );
            break;
          case 403:
            this.errorMessage.set(
              'Security validation failed. Please try again.',
            );
            break;
          case 409:
            await this.auth.restoreSession();

            if (this.auth.isAuthenticated()) {
              await this.router.navigateByUrl('/overview');
            } else {
              this.errorMessage.set(
                'Unable to restore your existing session.',
              );
            }
            break;
          case 429:
            this.errorMessage.set(
              'Too many attempts. Please try again later.',
            );
            break;
          default:
            this.errorMessage.set(
              'Sign-in is temporarily unavailable. Please try again.',
            );
        }
      } else {
        this.errorMessage.set(
          'Unable to sign in. Please try again.',
        );
      }
    } finally {
      this.form.controls.password.reset('');
      this.passwordVisible.set(false);
    }
  }
}
