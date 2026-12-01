export interface Organization {
  readonly organizationId: string;
  readonly name: string;
  readonly role: string;
}

export interface OrganizationContext {
  readonly organizationId: string;
  readonly role: string;
}
