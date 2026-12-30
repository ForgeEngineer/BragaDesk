import { Injectable, signal } from '@angular/core';
import { Company, Person } from './models';

/** Who the new task is about, already filled in; both null: nobody yet. */
export interface TaskSubject {
  company: Pick<Company, 'id' | 'name'> | null;
  person: Pick<Person, 'id' | 'name'> | null;
}

/** The window "Add a task", opened from any page. */
@Injectable({ providedIn: 'root' })
export class TaskFormService {
  readonly about = signal<TaskSubject | null>(null);

  open(company: TaskSubject['company'] = null, person: TaskSubject['person'] = null): void {
    this.about.set({ company, person });
  }

  close(): void {
    this.about.set(null);
  }
}
